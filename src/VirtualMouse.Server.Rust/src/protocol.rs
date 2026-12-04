use serde::Deserialize;
use std::io;
use tokio::io::{AsyncBufRead, AsyncBufReadExt};

pub const VERSION: i32 = 2;
const MAX_LINE: usize = 256;
const MAX_DELTA: i32 = 256;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Input {
    Move { dx: i32, dy: i32 },
    LeftDown,
    LeftUp,
    LeftClick,
    DoubleClick,
    RightClick,
}

#[derive(Deserialize)]
pub struct Message {
    #[serde(rename = "type")]
    pub kind: String,
    pub version: Option<i32>,
    pub token: Option<String>,
    dx: Option<i32>,
    dy: Option<i32>,
    button: Option<String>,
}

impl Message {
    pub fn input(&self) -> Option<Input> {
        match self.kind.as_str() {
            "move" => {
                let (dx, dy) = (self.dx?, self.dy?);
                let range = -MAX_DELTA..=MAX_DELTA;
                (range.contains(&dx) && range.contains(&dy)).then_some(Input::Move { dx, dy })
            }
            "left_down" => Some(Input::LeftDown),
            "left_up" => Some(Input::LeftUp),
            "click" => match self.button.as_deref() {
                Some("left") => Some(Input::LeftClick),
                Some("double") => Some(Input::DoubleClick),
                Some("right") => Some(Input::RightClick),
                _ => None,
            },
            _ => None,
        }
    }
}

pub async fn read_message(reader: &mut (impl AsyncBufRead + Unpin)) -> io::Result<Option<Message>> {
    let invalid = |message| io::Error::new(io::ErrorKind::InvalidData, message);
    let mut line = Vec::new();
    loop {
        let buffer = reader.fill_buf().await?;
        if buffer.is_empty() {
            return if line.is_empty() {
                Ok(None)
            } else {
                Err(invalid("Connection ended in the middle of a message."))
            };
        }
        let newline = buffer.iter().position(|byte| *byte == b'\n');
        let count = newline.unwrap_or(buffer.len());
        // The .NET limit counts UTF-16 code units, each represented by at most three UTF-8 bytes.
        if line.len() + count > MAX_LINE * 3 {
            return Err(invalid("Message exceeds the line length limit."));
        }
        line.extend_from_slice(&buffer[..count]);
        reader.consume(count + usize::from(newline.is_some()));
        if newline.is_some() {
            let text = std::str::from_utf8(&line)
                .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
            if text.encode_utf16().count() > MAX_LINE {
                return Err(invalid("Message exceeds the line length limit."));
            }
            let message: Message = serde_json::from_str(text)
                .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
            if message.kind.is_empty() {
                return Err(invalid("A message type is required."));
            }
            return Ok(Some(message));
        }
    }
}
