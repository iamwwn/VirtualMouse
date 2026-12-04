use crate::protocol::Input;

const EV_KEY: u16 = 1;
const EV_REL: u16 = 2;
const REL_X: u16 = 0;
const REL_Y: u16 = 1;
const BTN_LEFT: u16 = 0x110;
const BTN_RIGHT: u16 = 0x111;
const SYNC: Event = (0, 0, 0);

type Event = (u16, u16, i32);

fn encode(input: Input, events: &mut [Event; 8]) -> &[Event] {
    let count = match input {
        Input::Move { dx, dy } => {
            events[..3].copy_from_slice(&[(EV_REL, REL_X, dx), (EV_REL, REL_Y, dy), SYNC]);
            3
        }
        Input::LeftDown | Input::LeftUp => {
            events[..2].copy_from_slice(&[
                (EV_KEY, BTN_LEFT, i32::from(input == Input::LeftDown)),
                SYNC,
            ]);
            2
        }
        Input::LeftClick | Input::DoubleClick | Input::RightClick => {
            let button = if input == Input::RightClick {
                BTN_RIGHT
            } else {
                BTN_LEFT
            };
            events[..4].copy_from_slice(&[(EV_KEY, button, 1), SYNC, (EV_KEY, button, 0), SYNC]);
            if input == Input::DoubleClick {
                events.copy_within(..4, 4);
                8
            } else {
                4
            }
        }
    };
    &events[..count]
}

#[cfg(all(
    target_os = "linux",
    any(target_arch = "x86_64", target_arch = "aarch64")
))]
pub use device::UinputMouse;

#[cfg(all(
    target_os = "linux",
    any(target_arch = "x86_64", target_arch = "aarch64")
))]
mod device {
    use super::*;
    use crate::server::Mouse;
    use std::{
        fs::{File, OpenOptions},
        io::{self, Write},
        os::fd::AsRawFd,
    };

    const DEVICE: &str = "/dev/uinput";
    // Linux x64 and ARM64 UAPI requests and the 64-bit input_event layout.
    const UI_SET_EVBIT: u32 = 0x4004_5564;
    const UI_SET_KEYBIT: u32 = 0x4004_5565;
    const UI_SET_RELBIT: u32 = 0x4004_5566;
    const UI_DEV_SETUP: u32 = 0x405c_5503;
    const UI_DEV_CREATE: u32 = 0x5501;
    const EVENT_SIZE: usize = 24;

    #[repr(C)]
    struct Setup {
        id: [u16; 4],
        name: [u8; 80],
        ff_effects_max: u32,
    }

    const _: () = assert!(size_of::<Setup>() == 92);

    pub struct UinputMouse(File);

    impl UinputMouse {
        pub fn open() -> io::Result<Self> {
            let file = OpenOptions::new().write(true).open(DEVICE).map_err(|error| {
                io::Error::new(error.kind(), format!(
                    "Cannot open {DEVICE}: {error}. Check that uinput is loaded and the current user can write to the device."
                ))
            })?;
            let mouse = Self(file);
            mouse.configure(UI_SET_EVBIT, libc::c_ulong::from(EV_KEY))?;
            mouse.configure(UI_SET_EVBIT, libc::c_ulong::from(EV_REL))?;
            mouse.configure(UI_SET_KEYBIT, libc::c_ulong::from(BTN_LEFT))?;
            mouse.configure(UI_SET_KEYBIT, libc::c_ulong::from(BTN_RIGHT))?;
            mouse.configure(UI_SET_RELBIT, libc::c_ulong::from(REL_X))?;
            mouse.configure(UI_SET_RELBIT, libc::c_ulong::from(REL_Y))?;
            let mut setup = Setup {
                id: [0x06, 0, 0, 0],
                name: [0; 80],
                ff_effects_max: 0,
            };
            setup.name[..12].copy_from_slice(b"VirtualMouse");
            Self::ioctl(UI_DEV_SETUP, || {
                // The aligned setup buffer remains valid for the duration of ioctl.
                unsafe {
                    libc::ioctl(
                        mouse.0.as_raw_fd(),
                        UI_DEV_SETUP as _,
                        std::ptr::from_ref(&setup),
                    )
                }
            })?;
            mouse.configure(UI_DEV_CREATE, 0)?;
            Ok(mouse)
        }

        fn configure(&self, request: u32, value: libc::c_ulong) -> io::Result<()> {
            Self::ioctl(request, || {
                // These requests take integer arguments and the descriptor is live.
                unsafe { libc::ioctl(self.0.as_raw_fd(), request as _, value) }
            })
        }

        fn ioctl(request: u32, mut call: impl FnMut() -> libc::c_int) -> io::Result<()> {
            loop {
                if call() >= 0 {
                    return Ok(());
                }
                let error = io::Error::last_os_error();
                if error.kind() != io::ErrorKind::Interrupted {
                    return Err(io::Error::new(
                        error.kind(),
                        format!("{DEVICE} ioctl {request:#x}: {error}"),
                    ));
                }
            }
        }

        fn write_events(&mut self, events: &[Event]) -> io::Result<()> {
            let mut bytes = [0_u8; EVENT_SIZE * 8];
            let mut bytes = &mut bytes[..events.len() * EVENT_SIZE];
            for (event, &(kind, code, value)) in bytes.chunks_exact_mut(EVENT_SIZE).zip(events) {
                event[16..18].copy_from_slice(&kind.to_ne_bytes());
                event[18..20].copy_from_slice(&code.to_ne_bytes());
                event[20..24].copy_from_slice(&value.to_ne_bytes());
            }
            while !bytes.is_empty() {
                match self.0.write(bytes) {
                    Ok(count) if count > 0 && count % EVENT_SIZE == 0 => {
                        bytes = &mut bytes[count..]
                    }
                    Ok(_) => {
                        return Err(io::Error::other(format!(
                            "{DEVICE} returned an incomplete input event."
                        )))
                    }
                    Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
                    Err(error) => {
                        return Err(io::Error::new(
                            error.kind(),
                            format!("{DEVICE} write: {error}"),
                        ))
                    }
                }
            }
            Ok(())
        }
    }

    impl Mouse for UinputMouse {
        fn apply(&mut self, input: Input) -> io::Result<()> {
            let mut events = [SYNC; 8];
            if let Err(error) = self.write_events(encode(input, &mut events)) {
                if !matches!(input, Input::Move { .. }) {
                    if let Err(release) =
                        self.write_events(&[(EV_KEY, BTN_LEFT, 0), (EV_KEY, BTN_RIGHT, 0), SYNC])
                    {
                        return Err(io::Error::new(
                            error.kind(),
                            format!("{error} Button release also failed: {release}"),
                        ));
                    }
                }
                return Err(error);
            }
            Ok(())
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn encodes_relative_motion_and_synchronized_button_transitions() {
        let mut events = [SYNC; 8];
        assert_eq!(
            encode(Input::Move { dx: -42, dy: 17 }, &mut events),
            &[(2, 0, -42), (2, 1, 17), SYNC]
        );
        assert_eq!(encode(Input::LeftDown, &mut events), &[(1, 0x110, 1), SYNC]);
        assert_eq!(encode(Input::LeftUp, &mut events), &[(1, 0x110, 0), SYNC]);
        assert_eq!(
            encode(Input::RightClick, &mut events),
            &[(1, 0x111, 1), SYNC, (1, 0x111, 0), SYNC]
        );
        let click = [(1, 0x110, 1), SYNC, (1, 0x110, 0), SYNC];
        assert_eq!(encode(Input::LeftClick, &mut events), &click);
        assert_eq!(
            encode(Input::DoubleClick, &mut events),
            &[click, click].concat()
        );
    }
}
