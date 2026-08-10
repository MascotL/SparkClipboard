use serde_json::Value;

pub const MAX_FRAME_BYTES: usize = 1024 * 1024;

pub fn build_request(request_id: &str, method: &str, params: Value) -> Value {
    serde_json::json!({
        "version": 1,
        "requestId": request_id,
        "method": method,
        "params": params,
    })
}

pub fn encode_frame(value: &Value) -> Result<Vec<u8>, String> {
    let json = serde_json::to_vec(value).map_err(|error| error.to_string())?;
    if json.len() > MAX_FRAME_BYTES {
        return Err("Worker frame exceeds the 1 MiB protocol limit.".to_string());
    }
    let mut frame = Vec::with_capacity(json.len() + 4);
    frame.extend_from_slice(&(json.len() as u32).to_le_bytes());
    frame.extend_from_slice(&json);
    Ok(frame)
}

pub fn decode_frame(frame: &[u8]) -> Result<Value, String> {
    if frame.len() < 4 { return Err("Worker frame is missing its length prefix.".to_string()); }
    let length = u32::from_le_bytes(frame[..4].try_into().map_err(|_| "Invalid frame length.".to_string())?) as usize;
    if length > MAX_FRAME_BYTES || frame.len() != length + 4 { return Err("Worker frame length is invalid.".to_string()); }
    serde_json::from_slice(&frame[4..]).map_err(|error| error.to_string())
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn frames_use_a_little_endian_length_prefix() {
        let frame = encode_frame(&json!({ "version": 1, "method": "ping" })).unwrap();
        assert_eq!(u32::from_le_bytes(frame[..4].try_into().unwrap()) as usize, frame.len() - 4);
        assert_eq!(decode_frame(&frame).unwrap()["method"], "ping");
    }

    #[test]
    fn requests_use_the_contract_envelope() {
        let request = build_request("request-1", "list_clipboard_history", json!({ "pageSize": 50 }));
        assert_eq!(request["version"], 1);
        assert_eq!(request["requestId"], "request-1");
        assert_eq!(request["method"], "list_clipboard_history");
        assert_eq!(request["params"]["pageSize"], 50);
    }
}
