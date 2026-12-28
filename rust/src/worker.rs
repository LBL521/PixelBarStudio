use pixelbar_core::monitor::{Fault, Snapshot, Status};
use std::sync::{
    mpsc::{Receiver, RecvTimeoutError, TryRecvError},
    Arc, Mutex,
};

/// The UI coalesces refresh clicks in a one-slot channel. Never hold the
/// shared lock across HID calls or sleep while shutting down.
pub fn poll(
    shared: Arc<Mutex<Status>>,
    requests: Receiver<()>,
    mut read: impl FnMut() -> Result<Snapshot, Fault>,
) {
    loop {
        if matches!(requests.try_recv(), Err(TryRecvError::Disconnected)) {
            break;
        }
        let result = read();
        let delay = {
            let mut state = shared.lock().unwrap_or_else(|e| e.into_inner());
            state.record(result);
            state.delay()
        };
        if matches!(
            requests.recv_timeout(delay),
            Err(RecvTimeoutError::Disconnected)
        ) {
            break;
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::mpsc::{sync_channel, TrySendError};
    use std::time::{Duration, Instant};

    fn sample() -> Result<Snapshot, Fault> {
        let mut lamp = [0; 44];
        lamp[0] = 32;
        lamp[1] = 3;
        lamp[14] = 3;
        lamp[18] = 100;
        lamp[38] = 7;
        lamp[41] = 1;
        Snapshot::parse(&[0, 240, 180, 200, 0, 1, 2, 10, 255], &lamp, &[16, 12])
    }

    #[test]
    fn bursts_coalesce_and_do_not_block_the_worker() {
        let state = Arc::new(Mutex::new(Status::default()));
        let (tx, rx) = sync_channel(1);
        let mut sender = Some(tx);
        let mut calls = 0;
        poll(state.clone(), rx, || {
            assert!(state.try_lock().is_ok());
            calls += 1;
            if calls == 3 {
                sender.take();
                return sample();
            }
            let tx = sender.as_ref().unwrap();
            tx.try_send(()).unwrap();
            assert!(matches!(tx.try_send(()), Err(TrySendError::Full(()))));
            if calls == 1 {
                sample()
            } else {
                Err(Fault::Timeout)
            }
        });
        assert_eq!(state.lock().unwrap().counts(), (3, 2, 1));
    }

    fn unplug_scenario(mut query: impl FnMut() -> Result<Snapshot, Fault>) {
        let state = Arc::new(Mutex::new(Status::default()));
        let (tx, rx) = sync_channel(1);
        let mut sender = Some(tx);
        let mut calls = 0;
        let mut unplugged = Instant::now();
        poll(state.clone(), rx, || {
            calls += 1;
            match calls {
                1 => {
                    let result = query();
                    assert!(result.is_ok(), "first query: {result:?}");
                    sender.as_ref().unwrap().send(()).unwrap();
                    result
                }
                2 => {
                    unplugged = Instant::now();
                    Err(Fault::Missing)
                }
                3 => {
                    assert!(!state.lock().unwrap().connected());
                    assert!(unplugged.elapsed() >= Duration::from_millis(2900));
                    sender.take();
                    query()
                }
                _ => panic!("should have stopped"),
            }
        });
        let final_state = state.lock().unwrap();
        assert!(final_state.connected(), "{}", final_state.details());
        assert_eq!(final_state.counts(), (3, 2, 1));
    }

    #[test]
    fn reopens_after_simulated_disconnect_without_user_action() {
        unplug_scenario(sample);
    }

    #[test]
    #[ignore = "requires one connected A160; sends only status queries"]
    fn live_queries_around_injected_disconnect() {
        unplug_scenario(crate::device::read);
    }
}
