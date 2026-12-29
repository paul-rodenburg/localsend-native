//! The speed limit, shared by all transfers, and the measured speed of one.

use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{Duration, Instant};
use tokio::sync::Mutex;

#[derive(Default)]
pub struct Limiter {
    /// Bytes per second, 0 is unlimited.
    rate: AtomicU64,
    /// When the bytes that were let through are used up.
    next: Mutex<Option<Instant>>,
}

impl Limiter {
    pub fn set(&self, kilobytes: u64) {
        self.rate
            .store(kilobytes.saturating_mul(1000), Ordering::Relaxed);
    }

    pub fn active(&self) -> bool {
        self.rate.load(Ordering::Relaxed) > 0
    }

    /// Waits until `bytes` may pass.
    pub async fn pass(&self, bytes: usize) {
        let rate = self.rate.load(Ordering::Relaxed);
        if rate == 0 {
            return;
        }
        let start = {
            let mut next = self.next.lock().await;
            let now = Instant::now();
            let start = next.map_or(now, |next| next.max(now));
            *next = Some(start + Duration::from_secs_f64(bytes as f64 / rate as f64));
            start
        };
        tokio::time::sleep_until(start.into()).await;
    }
}

#[derive(Default)]
pub struct Speed {
    sample: Option<(Instant, u64)>,
    value: f64,
}

impl Speed {
    /// The average speed over the last seconds.
    pub fn update(&mut self, bytes: u64) -> u64 {
        let now = Instant::now();
        let Some((time, before)) = self.sample else {
            self.sample = Some((now, bytes));
            return 0;
        };
        let elapsed = now.duration_since(time).as_secs_f64();
        if elapsed >= 0.4 {
            let current = bytes.saturating_sub(before) as f64 / elapsed;
            self.value = if self.value == 0.0 {
                current
            } else {
                self.value * 0.7 + current * 0.3
            };
            self.sample = Some((now, bytes));
        }
        self.value as u64
    }

    /// A transfer that continues does not count the time in between.
    pub fn reset(&mut self) {
        *self = Self::default();
    }
}
