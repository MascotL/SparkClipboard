//! Clipboard panel presentation geometry: anchor resolution, work-area
//! placement and last-position persistence. Window orchestration lives in
//! `crate::window_manager`; this module stays free of window lifecycle.

pub mod anchors;
pub mod last_position;
pub mod placement;
