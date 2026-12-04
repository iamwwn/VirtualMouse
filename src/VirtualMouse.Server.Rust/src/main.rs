mod protocol;
mod server;
#[cfg(any(
    test,
    all(
        target_os = "linux",
        any(target_arch = "x86_64", target_arch = "aarch64")
    )
))]
mod uinput;

use protocol::Input;
use server::Mouse;
use std::{io, net::Ipv4Addr, process::ExitCode};
use tokio::net::TcpListener;

const USAGE: &str = "Usage: virtualmouse-server [--port 1024..65535] [--dry-run]";

struct Options {
    port: u16,
    dry_run: bool,
}

impl Options {
    fn parse(mut args: impl Iterator<Item = String>) -> Result<Option<Self>, String> {
        let mut options = Self {
            port: 49527,
            dry_run: false,
        };
        while let Some(arg) = args.next() {
            match arg.as_str() {
                "-h" | "--help" => return Ok(None),
                "--dry-run" => options.dry_run = true,
                "--port" => {
                    options.port = args
                        .next()
                        .and_then(|value| value.parse::<u16>().ok())
                        .filter(|port| *port >= 1024)
                        .ok_or("Expected a TCP port between 1024 and 65535.")?;
                }
                _ => return Err(format!("Unsupported argument: {arg}")),
            }
        }
        Ok(Some(options))
    }
}

struct DryRun;

impl Mouse for DryRun {
    fn apply(&mut self, input: Input) -> io::Result<()> {
        println!("{input:?}");
        Ok(())
    }
}

fn native_mouse() -> io::Result<Box<dyn Mouse>> {
    #[cfg(all(
        target_os = "linux",
        any(target_arch = "x86_64", target_arch = "aarch64")
    ))]
    return Ok(Box::new(uinput::UinputMouse::open()?));

    #[cfg(not(all(
        target_os = "linux",
        any(target_arch = "x86_64", target_arch = "aarch64")
    )))]
    Err(io::Error::new(
        io::ErrorKind::Unsupported,
        "Mouse injection requires Linux x64 or ARM64. Use --dry-run to test the protocol.",
    ))
}

async fn run(options: Options) -> io::Result<()> {
    let mut random = [0; 3];
    getrandom::fill(&mut random)
        .map_err(|error| io::Error::other(format!("Generating pairing code: {error}")))?;
    let token = format!("{:02X}{:02X}{:02X}", random[0], random[1], random[2]);
    let listener = TcpListener::bind((Ipv4Addr::UNSPECIFIED, options.port)).await?;
    let mouse: Box<dyn Mouse> = if options.dry_run {
        Box::new(DryRun)
    } else {
        native_mouse()?
    };
    #[cfg(unix)]
    let mut terminate = tokio::signal::unix::signal(tokio::signal::unix::SignalKind::terminate())?;
    let shutdown = async {
        #[cfg(unix)]
        tokio::select! {
            result = tokio::signal::ctrl_c() => result,
            _ = terminate.recv() => Ok(()),
        }
        #[cfg(not(unix))]
        tokio::signal::ctrl_c().await
    };

    println!("Virtual Mouse / Rust LAN server");
    println!(
        "Pairing code: {token}\nTCP port: {} | Ctrl+C to stop",
        options.port
    );
    println!("Use only on a trusted private LAN. Traffic is not encrypted.");
    if options.dry_run {
        println!("DRY RUN: mouse input is logged, not injected.");
    }
    match if_addrs::get_if_addrs() {
        Ok(interfaces) => {
            for interface in interfaces {
                if let std::net::IpAddr::V4(address) = interface.ip() {
                    if !address.is_loopback() {
                        println!("Connect to: {address}:{}", options.port);
                    }
                }
            }
        }
        Err(error) => eprintln!("Cannot list local IPv4 addresses: {error}"),
    }
    println!("Listening.");
    server::serve(listener, token, mouse, shutdown).await
}

#[tokio::main(flavor = "current_thread")]
async fn main() -> ExitCode {
    let options = match Options::parse(std::env::args().skip(1)) {
        Ok(Some(options)) => options,
        Ok(None) => {
            println!("{USAGE}");
            return ExitCode::SUCCESS;
        }
        Err(error) => {
            eprintln!("{error}\n{USAGE}");
            return ExitCode::from(2);
        }
    };
    match run(options).await {
        Ok(()) => ExitCode::SUCCESS,
        Err(error) => {
            eprintln!("Server failed: {error}");
            ExitCode::FAILURE
        }
    }
}
