//! Serialization and validation of the persisted last-closed placement.

use serde::{Deserialize, Serialize};
use serde_json::Value;

#[derive(Clone, Debug, PartialEq, Eq, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct LastClosedPlacement {
    pub monitor_id: String,
    pub x: i32,
    pub y: i32,
    pub width: i32,
    pub height: i32,
    pub dpi: u32,
}

pub fn parse(value: &Value) -> Option<LastClosedPlacement> {
    let placement: LastClosedPlacement = serde_json::from_value(value.clone()).ok()?;
    if placement.monitor_id.is_empty()
        || placement.monitor_id.len() > 256
        || placement.width < 1
        || placement.height < 1
        || placement.dpi < 96
        || placement.dpi > 768
    {
        return None;
    }
    Some(placement)
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn parses_worker_dto() {
        let placement = parse(&json!({
            "monitorId": "\\\\.\\DISPLAY1",
            "x": 1210,
            "y": 680,
            "width": 520,
            "height": 620,
            "dpi": 144
        }))
        .unwrap();
        assert_eq!(placement.monitor_id, "\\\\.\\DISPLAY1");
        assert_eq!(placement.x, 1210);
        assert_eq!(placement.dpi, 144);
    }

    #[test]
    fn rejects_invalid_bounds() {
        assert!(parse(&json!({ "monitorId": "X", "x": 0, "y": 0, "width": 0, "height": 620, "dpi": 144 })).is_none());
        assert!(parse(&json!({ "monitorId": "", "x": 0, "y": 0, "width": 520, "height": 620, "dpi": 144 })).is_none());
    }
}
