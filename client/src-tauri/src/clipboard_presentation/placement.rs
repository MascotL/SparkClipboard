//! Pure window-placement resolution: preferred gravity, screen-edge flipping
//! and final clamping inside the monitor work area.

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Point {
    pub x: i32,
    pub y: i32,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Size {
    pub width: i32,
    pub height: i32,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct WorkArea {
    pub left: i32,
    pub top: i32,
    pub right: i32,
    pub bottom: i32,
}

/// Small visual gap between the anchor and the panel edge.
pub const DEFAULT_GAP: i32 = 8;

/// Picks the first fully visible candidate, otherwise clamps the preferred
/// below-right candidate into the work area.
pub fn resolve(anchor: Point, window: Size, work_area: WorkArea, gap: i32) -> Point {
    let width = window.width.max(1);
    let height = window.height.max(1);
    let preferred = Point {
        x: anchor.x.saturating_add(gap),
        y: anchor.y.saturating_add(gap),
    };
    let candidates = [
        preferred,
        Point {
            x: anchor.x.saturating_sub(width).saturating_sub(gap),
            y: anchor.y.saturating_add(gap),
        },
        Point {
            x: anchor.x.saturating_add(gap),
            y: anchor.y.saturating_sub(height).saturating_sub(gap),
        },
        Point {
            x: anchor.x.saturating_sub(width).saturating_sub(gap),
            y: anchor.y.saturating_sub(height).saturating_sub(gap),
        },
    ];
    candidates
        .into_iter()
        .find(|candidate| fits(*candidate, width, height, work_area))
        .unwrap_or_else(|| clamp(preferred, width, height, work_area))
}

pub fn clamp(point: Point, width: i32, height: i32, work_area: WorkArea) -> Point {
    let max_x = (work_area.right - width.max(1)).max(work_area.left);
    let max_y = (work_area.bottom - height.max(1)).max(work_area.top);
    Point {
        x: point.x.clamp(work_area.left, max_x),
        y: point.y.clamp(work_area.top, max_y),
    }
}

fn fits(point: Point, width: i32, height: i32, work_area: WorkArea) -> bool {
    point.x >= work_area.left
        && point.y >= work_area.top
        && point.x.saturating_add(width) <= work_area.right
        && point.y.saturating_add(height) <= work_area.bottom
}

#[cfg(test)]
mod tests {
    use super::*;

    fn work_area() -> WorkArea {
        WorkArea { left: 0, top: 0, right: 1920, bottom: 1040 }
    }

    #[test]
    fn prefers_below_right() {
        let point = resolve(Point { x: 100, y: 100 }, Size { width: 320, height: 480 }, work_area(), 8);
        assert_eq!(point, Point { x: 108, y: 108 });
    }

    #[test]
    fn flips_to_below_left_when_right_edge_overflows() {
        let point = resolve(Point { x: 1800, y: 100 }, Size { width: 320, height: 480 }, work_area(), 8);
        assert_eq!(point, Point { x: 1800 - 320 - 8, y: 108 });
    }

    #[test]
    fn flips_above_when_bottom_overflows() {
        let point = resolve(Point { x: 100, y: 1000 }, Size { width: 320, height: 480 }, work_area(), 8);
        assert_eq!(point, Point { x: 108, y: 1000 - 480 - 8 });
    }

    #[test]
    fn clamps_when_window_is_larger_than_work_area() {
        let point = resolve(Point { x: 1800, y: 1000 }, Size { width: 2500, height: 2000 }, work_area(), 8);
        assert_eq!(point, Point { x: 0, y: 0 });
    }

    #[test]
    fn handles_negative_anchor_without_overflow() {
        let point = resolve(Point { x: i32::MIN, y: i32::MIN }, Size { width: 320, height: 480 }, work_area(), 8);
        assert_eq!(point, Point { x: 0, y: 0 });
    }
}
