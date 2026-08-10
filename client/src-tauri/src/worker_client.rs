use std::{
    env,
    path::PathBuf,
    process::Command,
    sync::{Arc, atomic::{AtomicU64, Ordering}},
    time::{Duration, SystemTime, UNIX_EPOCH},
};

#[cfg(windows)]
use std::os::windows::process::CommandExt;

use serde::Serialize;
use serde_json::{json, Value};
use tauri::{AppHandle, Emitter, Manager};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
#[cfg(windows)]
use tokio::net::windows::named_pipe::{ClientOptions, NamedPipeClient};

use crate::worker_protocol::{build_request, decode_frame, encode_frame, MAX_FRAME_BYTES};

pub const DEFAULT_PIPE_NAME: &str = r"\\.\pipe\SparkClipboard.Worker.v1";
const CONNECT_RETRY_MS: [u64; 7] = [100, 200, 400, 800, 1600, 2000, 2000];
const WORKER_LAUNCH_COOLDOWN_MS: u64 = 5_000;

#[cfg(windows)]
const CREATE_NO_WINDOW: u32 = 0x0800_0000;

#[derive(Default)]
struct WorkerEventCursor {
    instance_id: Option<String>,
    last_sequence: Option<u64>,
}

enum WorkerEventDecision {
    Deliver,
    Resync(&'static str),
    Ignore,
}

impl WorkerEventCursor {
    fn connected(&mut self, instance_id: String) -> &'static str {
        let reason = match self.instance_id.as_deref() {
            None => "initialReady",
            Some(previous) if previous == instance_id => "reconnected",
            Some(_) => "instanceChanged",
        };
        self.instance_id = Some(instance_id);
        self.last_sequence = None;
        reason
    }

    fn observe(&mut self, instance_id: &str, sequence: u64) -> WorkerEventDecision {
        if sequence == 0 { return WorkerEventDecision::Resync("protocolChanged"); }
        if self.instance_id.as_deref() != Some(instance_id) {
            self.instance_id = Some(instance_id.to_string());
            self.last_sequence = Some(sequence);
            return WorkerEventDecision::Resync("instanceChanged");
        }
        match self.last_sequence {
            None => {
                self.last_sequence = Some(sequence);
                WorkerEventDecision::Deliver
            }
            Some(last) if sequence <= last => WorkerEventDecision::Ignore,
            Some(last) if sequence != last + 1 => {
                self.last_sequence = Some(sequence);
                WorkerEventDecision::Resync("sequenceGap")
            }
            Some(_) => {
                self.last_sequence = Some(sequence);
                WorkerEventDecision::Deliver
            }
        }
    }
}

fn emit_resynced(app: &AppHandle, worker_instance_id: &str, reason: &str) {
    let _ = app.emit_to("clipboard", "connection.resynced", json!({
        "workerInstanceId": worker_instance_id,
        "reason": reason,
    }));
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct WorkerCommandError {
    pub code: String,
    pub message: String,
}

impl WorkerCommandError {
    fn unavailable(message: impl Into<String>) -> Self {
        Self { code: "WORKER_UNAVAILABLE".into(), message: message.into() }
    }

    fn protocol(message: impl Into<String>) -> Self {
        Self { code: "COMMUNICATION_PROTOCOL_ERROR".into(), message: message.into() }
    }

    fn connect_timeout(message: impl Into<String>) -> Self {
        Self { code: "WORKER_CONNECT_TIMEOUT".into(), message: message.into() }
    }
}

#[derive(Clone)]
pub struct WorkerClient {
    pipe_name: String,
    request_sequence: Arc<AtomicU64>,
    next_worker_launch_after_ms: Arc<AtomicU64>,
}

impl Default for WorkerClient {
    fn default() -> Self {
        Self {
            pipe_name: DEFAULT_PIPE_NAME.into(),
            request_sequence: Arc::new(AtomicU64::new(0)),
            next_worker_launch_after_ms: Arc::new(AtomicU64::new(0)),
        }
    }
}

impl WorkerClient {
    /// Opens a dedicated subscription pipe. Command calls intentionally keep using
    /// short-lived pipes, so a slow action can never starve Worker event delivery.
    pub fn start_event_listener(&self, app: AppHandle) {
        let client = self.clone();
        tauri::async_runtime::spawn(async move {
            let mut cursor = WorkerEventCursor::default();
            loop {
                let mut pipe = match client.connect().await {
                    Ok(pipe) => pipe,
                    Err(_) => {
                        tokio::time::sleep(Duration::from_secs(2)).await;
                        continue;
                    }
                };

                let ping = client.call_on_pipe(&mut pipe, "ping", json!({})).await;
                let worker_instance_id = ping.as_ref().ok()
                    .filter(|value| value.get("protocolVersion").and_then(Value::as_u64) == Some(1))
                    .and_then(|value| value.get("workerInstanceId").and_then(Value::as_str))
                    .map(str::to_owned);
                let Some(worker_instance_id) = worker_instance_id else {
                    tokio::time::sleep(Duration::from_secs(2)).await;
                    continue;
                };
                #[cfg(windows)]
                match client.call("get_input_bindings", json!({})).await {
                    Ok(bindings) => match crate::input::apply_input_bindings(&app, &bindings) {
                        Ok(()) => {
                            eprintln!("SparkClipboard input: initial input bindings applied.");
                            if app.get_webview_window("clipboard").and_then(|window| window.is_visible().ok()).unwrap_or(false) {
                                let _ = crate::input::enable_navigation(&app);
                                let _ = crate::input::enable_outside_click(&app);
                            }
                            let _ = app.emit_to("clipboard", "clipboard-navigation-bindings-changed", bindings);
                        }
                        Err(error) => eprintln!("Unable to apply initial input bindings: {error}"),
                    },
                    Err(error) => eprintln!("Input bindings unavailable; global shortcuts and the keyboard hook will remain disabled: {}", error.code),
                }
                let reason = cursor.connected(worker_instance_id.clone());
                emit_resynced(&app, &worker_instance_id, reason);

                // Worker sends event frames without requestId after this handshake.
                while let Ok(message) = read_frame(&mut pipe).await {
                    if let Some(event_name) = message.get("event").and_then(Value::as_str) {
                        let Some(event_instance_id) = message.get("workerInstanceId").and_then(Value::as_str) else {
                            emit_resynced(&app, &worker_instance_id, "protocolChanged");
                            break;
                        };
                        let Some(event_sequence) = message.get("eventSequence").and_then(Value::as_u64) else {
                            emit_resynced(&app, event_instance_id, "protocolChanged");
                            break;
                        };
                        match cursor.observe(event_instance_id, event_sequence) {
                            WorkerEventDecision::Deliver => {}
                            WorkerEventDecision::Resync(reason) => {
                                emit_resynced(&app, event_instance_id, reason);
                                continue;
                            }
                            WorkerEventDecision::Ignore => continue,
                        }
                        let payload = message.get("payload").cloned().unwrap_or(Value::Null);
                        #[cfg(windows)]
                        if event_name == "config.changed"
                            && matches!(
                                payload.get("group").and_then(Value::as_str),
                                Some("clipboard.activation" | "clipboard.navigation")
                            )
                        {
                            match client.call("get_input_bindings", json!({})).await {
                                Ok(bindings) => match crate::input::apply_input_bindings(&app, &bindings) {
                                    Ok(()) => {
                                        eprintln!("SparkClipboard input: input bindings refreshed after configuration change.");
                                        if app.get_webview_window("clipboard").and_then(|window| window.is_visible().ok()).unwrap_or(false) {
                                            let _ = crate::input::enable_navigation(&app);
                                            let _ = crate::input::enable_outside_click(&app);
                                        }
                                        let _ = app.emit_to("clipboard", "clipboard-navigation-bindings-changed", bindings);
                                    }
                                    Err(error) => eprintln!("Unable to apply input bindings: {error}"),
                                },
                                Err(error) => eprintln!("Unable to refresh input bindings: {}", error.code),
                            }
                        }
                        let _ = app.emit_to("clipboard", event_name, payload);
                    }
                }
                tokio::time::sleep(Duration::from_secs(2)).await;
            }
        });
    }

    pub async fn call(&self, method: &str, params: Value) -> Result<Value, WorkerCommandError> {
        let mut pipe = self.connect().await?;
        let ping = self.call_on_pipe(&mut pipe, "ping", json!({})).await?;
        if ping.get("protocolVersion").and_then(Value::as_u64) != Some(1) {
            return Err(WorkerCommandError::protocol("Worker ping did not confirm protocolVersion 1."));
        }
        self.call_on_pipe(&mut pipe, method, params).await
    }

    #[cfg(windows)]
    async fn connect(&self) -> Result<NamedPipeClient, WorkerCommandError> {
        let mut last_error = None;
        for (attempt, delay) in CONNECT_RETRY_MS.iter().enumerate() {
            match ClientOptions::new().open(&self.pipe_name) {
                Ok(pipe) => return Ok(pipe),
                Err(error) => {
                    last_error = Some(error.to_string());
                    if attempt == 0 { self.launch_worker_if_due(); }
                    tokio::time::sleep(Duration::from_millis(*delay)).await;
                }
            }
        }
        Err(WorkerCommandError::connect_timeout(format!(
            "Unable to connect to SparkClipboard Worker after {} ms: {}",
            CONNECT_RETRY_MS.iter().sum::<u64>(),
            last_error.unwrap_or_else(|| "unknown pipe error".into())
        )))
    }

    #[cfg(not(windows))]
    async fn connect(&self) -> Result<(), WorkerCommandError> {
        Err(WorkerCommandError::unavailable("SparkClipboard Worker is available only on Windows."))
    }

    #[cfg(windows)]
    async fn call_on_pipe(&self, pipe: &mut NamedPipeClient, method: &str, params: Value) -> Result<Value, WorkerCommandError> {
        let request_id = format!("tauri-{}-{}", std::process::id(), self.request_sequence.fetch_add(1, Ordering::Relaxed));
        let frame = encode_frame(&build_request(&request_id, method, params))
            .map_err(WorkerCommandError::protocol)?;
        pipe.write_all(&frame).await.map_err(|error| WorkerCommandError::unavailable(error.to_string()))?;
        pipe.flush().await.map_err(|error| WorkerCommandError::unavailable(error.to_string()))?;

        loop {
            let message = read_frame(pipe).await?;
            if message.get("event").and_then(Value::as_str).is_some() {
                // 常驻订阅连接是唯一转发事件的一端；短请求连接仅跳过它们。
                continue;
            }
            if message.get("requestId").and_then(Value::as_str) != Some(request_id.as_str()) { continue; }
            if let Some(error) = message.get("error") {
                return Err(WorkerCommandError {
                    code: error.get("code").and_then(Value::as_str).unwrap_or("INTERNAL_ERROR").to_string(),
                    message: error.get("message").and_then(Value::as_str).unwrap_or("Worker request failed.").to_string(),
                });
            }
            return Ok(message.get("result").cloned().unwrap_or(Value::Null));
        }
    }

    #[cfg(windows)]
    fn launch_worker_if_due(&self) {
        let now_ms = SystemTime::now().duration_since(UNIX_EPOCH)
            .unwrap_or_default().as_millis().min(u128::from(u64::MAX)) as u64;
        let next_allowed = self.next_worker_launch_after_ms.load(Ordering::Acquire);
        if now_ms < next_allowed { return; }
        if self.next_worker_launch_after_ms.compare_exchange(
            next_allowed,
            now_ms.saturating_add(WORKER_LAUNCH_COOLDOWN_MS),
            Ordering::AcqRel,
            Ordering::Acquire,
        ).is_err() { return; }
        let executable = worker_executable_path();
        if !executable.is_file() { return; }
        let _ = Command::new(executable)
            .creation_flags(CREATE_NO_WINDOW)
            .arg("--pipe-name")
            .arg(self.pipe_name.trim_start_matches(r"\\.\pipe\"))
            .arg("--parent-pid")
            .arg(std::process::id().to_string())
            .arg("--data-dir")
            .arg(worker_data_directory())
            .spawn();
    }
}

#[cfg(windows)]
async fn read_frame(pipe: &mut NamedPipeClient) -> Result<Value, WorkerCommandError> {
    let mut prefix = [0_u8; 4];
    pipe.read_exact(&mut prefix).await.map_err(|error| WorkerCommandError::unavailable(error.to_string()))?;
    let length = u32::from_le_bytes(prefix) as usize;
    if length > MAX_FRAME_BYTES {
        return Err(WorkerCommandError::protocol("Worker sent a frame larger than 1 MiB."));
    }
    let mut payload = vec![0_u8; length];
    pipe.read_exact(&mut payload).await.map_err(|error| WorkerCommandError::unavailable(error.to_string()))?;
    let mut frame = prefix.to_vec();
    frame.extend_from_slice(&payload);
    decode_frame(&frame).map_err(WorkerCommandError::protocol)
}

#[cfg(windows)]
fn worker_executable_path() -> PathBuf {
    #[cfg(debug_assertions)]
    {
        PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("../../src/SparkClipboard.Worker/bin/Debug/net8.0-windows/SparkClipboard.Worker.exe")
    }
    #[cfg(not(debug_assertions))]
    {
        std::env::current_exe().ok().and_then(|path| path.parent().map(|parent| parent.join("SparkClipboard.Worker.exe")))
            .unwrap_or_else(|| PathBuf::from("SparkClipboard.Worker.exe"))
    }
}

#[cfg(windows)]
fn worker_data_directory() -> PathBuf {
    env::var_os("SPARKCLIPBOARD_WORKER_DATA_DIR")
        .filter(|value| !value.is_empty())
        .map(PathBuf::from)
        .unwrap_or_else(|| {
            let executable_dir = env::current_exe().ok()
                .and_then(|path| path.parent().map(PathBuf::from))
                .unwrap_or_else(|| PathBuf::from("."));
            portable_worker_data_directory(&executable_dir)
        })
}

#[cfg(windows)]
fn portable_worker_data_directory(executable_dir: &std::path::Path) -> PathBuf {
    executable_dir.join("Data").join("worker")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn default_client_uses_the_documented_pipe_name() {
        assert_eq!(WorkerClient::default().pipe_name, DEFAULT_PIPE_NAME);
    }

    #[test]
    fn cursor_detects_event_sequence_gaps_and_duplicates() {
        let mut cursor = WorkerEventCursor::default();
        assert_eq!(cursor.connected("worker-a".into()), "initialReady");
        assert!(matches!(cursor.observe("worker-a", 1), WorkerEventDecision::Deliver));
        assert!(matches!(cursor.observe("worker-a", 3), WorkerEventDecision::Resync("sequenceGap")));
        assert!(matches!(cursor.observe("worker-a", 3), WorkerEventDecision::Ignore));
    }

    #[test]
    fn cursor_detects_worker_instance_changes() {
        let mut cursor = WorkerEventCursor::default();
        cursor.connected("worker-a".into());
        assert!(matches!(cursor.observe("worker-b", 1), WorkerEventDecision::Resync("instanceChanged")));
    }

    #[test]
    fn protocol_errors_use_the_public_communication_code() {
        assert_eq!(WorkerCommandError::protocol("bad frame").code, "COMMUNICATION_PROTOCOL_ERROR");
    }

    #[cfg(windows)]
    #[test]
    fn portable_worker_data_is_a_data_sibling_of_the_executable_directory() {
        let executable_dir = PathBuf::from(r"D:\Apps\SparkClipboardPortable\App");
        assert_eq!(portable_worker_data_directory(&executable_dir), executable_dir.join("Data").join("worker"));
    }
}
