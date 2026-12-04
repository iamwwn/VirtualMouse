use crate::protocol::{read_message, Input, VERSION};
use std::{
    future::Future,
    io,
    sync::{Arc, Mutex},
    time::Duration,
};
use subtle::ConstantTimeEq;
use tokio::{
    io::{AsyncRead, AsyncWrite, AsyncWriteExt, BufReader},
    net::TcpListener,
    sync::{Mutex as AsyncMutex, MutexGuard},
    task::JoinSet,
    time::{timeout_at, Instant},
};

const MAX_CONNECTIONS: usize = 8;
const AUTH_TIMEOUT: Duration = Duration::from_secs(10);
const IDLE_TIMEOUT: Duration = Duration::from_secs(15);
const BLOCK_DURATION: Duration = Duration::from_secs(30);
const RATE_WINDOW: Duration = Duration::from_secs(1);
const MAX_MESSAGES: u32 = 500;

pub trait Mouse: Send {
    fn apply(&mut self, input: Input) -> io::Result<()>;
}

#[derive(Default)]
struct Pairing {
    failures: u8,
    blocked_until: Option<Instant>,
}

impl Pairing {
    fn blocked(&self) -> bool {
        self.blocked_until
            .is_some_and(|until| until > Instant::now())
    }

    fn record_failure(&mut self) {
        self.failures += 1;
        if self.failures == 5 {
            self.blocked_until = Some(Instant::now() + BLOCK_DURATION);
            self.failures = 0;
        }
    }
}

struct State {
    token: String,
    pairing: Mutex<Pairing>,
    mouse: AsyncMutex<Box<dyn Mouse>>,
}

impl State {
    fn new(token: String, mouse: Box<dyn Mouse>) -> Self {
        Self {
            token,
            pairing: Mutex::default(),
            mouse: AsyncMutex::new(mouse),
        }
    }
}

struct Controller<'a> {
    mouse: MutexGuard<'a, Box<dyn Mouse>>,
    peer: &'a str,
    left_held: bool,
}

impl Controller<'_> {
    fn apply(&mut self, input: Input) -> io::Result<()> {
        match input {
            Input::LeftDown if !self.left_held => {
                self.left_held = true;
                self.mouse.apply(input)
            }
            Input::LeftUp if self.left_held => {
                self.mouse.apply(input)?;
                self.left_held = false;
                Ok(())
            }
            Input::LeftDown | Input::LeftUp => Ok(()),
            _ => self.mouse.apply(input),
        }
    }
}

impl Drop for Controller<'_> {
    fn drop(&mut self) {
        if self.left_held {
            if let Err(error) = self.mouse.apply(Input::LeftUp) {
                eprintln!(
                    "Failed to release the left mouse button ({}): {error}",
                    self.peer
                );
            }
        }
        println!("Controller disconnected: {}", self.peer);
    }
}

pub async fn serve(
    listener: TcpListener,
    token: String,
    mouse: Box<dyn Mouse>,
    shutdown: impl Future<Output = io::Result<()>>,
) -> io::Result<()> {
    let state = Arc::new(State::new(token, mouse));
    let mut connections = JoinSet::new();
    tokio::pin!(shutdown);
    let result = loop {
        tokio::select! {
            biased;
            result = &mut shutdown => break result,
            Some(result) = connections.join_next(), if !connections.is_empty() => {
                if let Err(error) = result {
                    eprintln!("Connection task failed: {error}");
                }
            }
            accepted = listener.accept() => {
                let (client, peer) = match accepted {
                    Ok(connection) => connection,
                    Err(error) => break Err(error),
                };
                if connections.len() >= MAX_CONNECTIONS {
                    eprintln!("Connection rejected: too many pending connections ({peer})");
                    continue;
                }
                if let Err(error) = client.set_nodelay(true) {
                    eprintln!("Cannot configure TCP connection ({peer}): {error}");
                    continue;
                }
                let state = Arc::clone(&state);
                connections.spawn(async move {
                    let peer = peer.to_string();
                    if let Err(error) = session(client, &state, &peer).await {
                        eprintln!("Connection error ({peer}): {error}");
                    }
                });
            }
        }
    };
    drop(listener);
    connections.abort_all();
    while let Some(result) = connections.join_next().await {
        if let Err(error) = result {
            if !error.is_cancelled() {
                eprintln!("Connection task failed: {error}");
            }
        }
    }
    result
}

async fn reply(
    writer: &mut (impl AsyncWrite + Unpin),
    line: &str,
    deadline: Instant,
) -> io::Result<()> {
    timeout_at(deadline, writer.write_all(line.as_bytes())).await?
}

async fn reject(
    writer: &mut (impl AsyncWrite + Unpin),
    peer: &str,
    reason: &str,
    deadline: Instant,
) -> io::Result<()> {
    eprintln!("Connection rejected ({peer}): {reason}");
    let line = format!("{{\"type\":\"error\",\"error\":\"{reason}\"}}\n");
    reply(writer, &line, deadline).await
}

async fn session(
    stream: impl AsyncRead + AsyncWrite + Unpin,
    state: &State,
    peer: &str,
) -> io::Result<()> {
    let (reader, mut writer) = tokio::io::split(stream);
    let mut reader = BufReader::with_capacity(1024, reader);
    let deadline = Instant::now() + AUTH_TIMEOUT;
    if state
        .pairing
        .lock()
        .expect("pairing lock poisoned")
        .blocked()
    {
        return reject(&mut writer, peer, "pairing_throttled", deadline).await;
    }
    let Some(auth) = timeout_at(deadline, read_message(&mut reader)).await?? else {
        return Ok(());
    };
    let rejection = {
        let mut pairing = state.pairing.lock().expect("pairing lock poisoned");
        if pairing.blocked() {
            Some("pairing_throttled")
        } else if auth.kind != "auth"
            || auth.version != Some(VERSION)
            || !auth
                .token
                .is_some_and(|token| token.as_bytes().ct_eq(state.token.as_bytes()).into())
        {
            pairing.record_failure();
            Some("authentication_failed")
        } else {
            None
        }
    };
    if let Some(reason) = rejection {
        return reject(&mut writer, peer, reason, deadline).await;
    }
    let Ok(mouse) = state.mouse.try_lock() else {
        return reject(&mut writer, peer, "controller_busy", deadline).await;
    };
    let mut controller = Controller {
        mouse,
        peer,
        left_held: false,
    };
    reply(
        &mut writer,
        &format!("{{\"type\":\"ready\",\"version\":{VERSION}}}\n"),
        deadline,
    )
    .await?;
    println!("Controller connected: {peer}");

    let mut window = Instant::now();
    let mut received = 0;
    loop {
        let deadline = Instant::now() + IDLE_TIMEOUT;
        let Some(message) = timeout_at(deadline, read_message(&mut reader)).await?? else {
            return Ok(());
        };
        let now = Instant::now();
        if now.duration_since(window) >= RATE_WINDOW {
            window = now;
            received = 0;
        }
        received += 1;
        if received > MAX_MESSAGES {
            return reject(&mut writer, peer, "rate_limit", deadline).await;
        }
        if message.kind == "ping" {
            reply(&mut writer, "{\"type\":\"pong\"}\n", deadline).await?;
        } else {
            match message.input() {
                Some(input)
                    if !(controller.left_held
                        && matches!(input, Input::LeftClick | Input::DoubleClick)) =>
                {
                    controller.apply(input)?;
                }
                _ => return reject(&mut writer, peer, "invalid_input", deadline).await,
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use tokio::io::{AsyncBufReadExt, DuplexStream};
    use tokio::task::JoinHandle;

    const AUTH: &str = "{\"type\":\"auth\",\"token\":\"ABC123\",\"version\":2}\n";
    const READY: &str = "{\"type\":\"ready\",\"version\":2}\n";

    struct Recorder(Arc<Mutex<Vec<Input>>>);

    impl Mouse for Recorder {
        fn apply(&mut self, input: Input) -> io::Result<()> {
            self.0.lock().unwrap().push(input);
            Ok(())
        }
    }

    fn fixture() -> (Arc<State>, Arc<Mutex<Vec<Input>>>) {
        let events = Arc::new(Mutex::new(Vec::new()));
        (
            Arc::new(State::new(
                "ABC123".into(),
                Box::new(Recorder(events.clone())),
            )),
            events,
        )
    }

    fn connect(state: &Arc<State>) -> (BufReader<DuplexStream>, JoinHandle<io::Result<()>>) {
        let (client, server) = tokio::io::duplex(8192);
        let state = state.clone();
        (
            BufReader::new(client),
            tokio::spawn(async move { session(server, &state, "test").await }),
        )
    }

    async fn receive(client: &mut BufReader<DuplexStream>, expected: &str) {
        let mut line = String::new();
        client.read_line(&mut line).await.unwrap();
        assert_eq!(line, expected);
    }

    async fn send(client: &mut BufReader<DuplexStream>, data: &str) {
        client.get_mut().write_all(data.as_bytes()).await.unwrap();
    }

    #[tokio::test]
    async fn android_session_releases_drag_on_disconnect_and_excludes_second_controller() {
        let (state, events) = fixture();
        let (mut client, first) = connect(&state);
        send(&mut client, AUTH).await;
        receive(&mut client, READY).await;
        let (mut other, second) = connect(&state);
        send(&mut other, AUTH).await;
        receive(
            &mut other,
            "{\"type\":\"error\",\"error\":\"controller_busy\"}\n",
        )
        .await;
        second.await.unwrap().unwrap();

        send(
            &mut client,
            concat!(
                "{\"type\":\"click\",\"button\":\"left\"}\n",
                "{\"type\":\"click\",\"button\":\"double\"}\n",
                "{\"type\":\"click\",\"button\":\"right\"}\n",
                "{\"type\":\"left_down\"}\n{\"type\":\"left_down\"}\n",
                "{\"type\":\"move\",\"dx\":-256,\"dy\":256}\n{\"type\":\"ping\"}\n"
            ),
        )
        .await;
        receive(&mut client, "{\"type\":\"pong\"}\n").await;
        drop(client);
        first.await.unwrap().unwrap();
        assert_eq!(
            *events.lock().unwrap(),
            [
                Input::LeftClick,
                Input::DoubleClick,
                Input::RightClick,
                Input::LeftDown,
                Input::Move { dx: -256, dy: 256 },
                Input::LeftUp,
            ]
        );
        let (mut client, new) = connect(&state);
        send(&mut client, AUTH).await;
        receive(&mut client, READY).await;
        drop(client);
        new.await.unwrap().unwrap();
    }

    #[tokio::test]
    async fn cancelled_session_releases_held_button() {
        let (state, events) = fixture();
        let (mut client, session) = connect(&state);
        send(&mut client, AUTH).await;
        receive(&mut client, READY).await;
        send(
            &mut client,
            "{\"type\":\"left_down\"}\n{\"type\":\"ping\"}\n",
        )
        .await;
        receive(&mut client, "{\"type\":\"pong\"}\n").await;
        session.abort();
        assert!(session.await.unwrap_err().is_cancelled());
        assert_eq!(*events.lock().unwrap(), [Input::LeftDown, Input::LeftUp]);
    }

    #[tokio::test]
    async fn wrong_code_or_version_counts_towards_throttle() {
        let (state, events) = fixture();
        for index in 0..5 {
            let (mut client, session) = connect(&state);
            let auth = if index % 2 == 0 {
                AUTH.replace("ABC123", "000000")
            } else {
                AUTH.replace(":2", ":1")
            };
            send(&mut client, &auth).await;
            receive(
                &mut client,
                "{\"type\":\"error\",\"error\":\"authentication_failed\"}\n",
            )
            .await;
            session.await.unwrap().unwrap();
        }
        let (mut client, session) = connect(&state);
        receive(
            &mut client,
            "{\"type\":\"error\",\"error\":\"pairing_throttled\"}\n",
        )
        .await;
        session.await.unwrap().unwrap();
        assert!(events.lock().unwrap().is_empty());
    }

    #[tokio::test]
    async fn rejects_invalid_delta_and_overlong_frame_without_injection() {
        let (state, events) = fixture();
        let (mut client, session) = connect(&state);
        send(&mut client, AUTH).await;
        receive(&mut client, READY).await;
        send(&mut client, "{\"type\":\"move\",\"dx\":257,\"dy\":0}\n").await;
        receive(
            &mut client,
            "{\"type\":\"error\",\"error\":\"invalid_input\"}\n",
        )
        .await;
        session.await.unwrap().unwrap();

        let (mut client, session) = connect(&state);
        send(&mut client, &format!("{AUTH}{}\n", " ".repeat(257))).await;
        receive(&mut client, READY).await;
        assert_eq!(
            session.await.unwrap().unwrap_err().to_string(),
            "Message exceeds the line length limit."
        );
        assert!(events.lock().unwrap().is_empty());
    }
}
