# Window manager

Open **Window manager** in the sidebar. It discovers visible Roblox Player windows in the current Windows session, including clients launched before the manager. Tracked clients show their account name; other windows show a PID instead of guessing the account.

Each card provides a live DWM thumbnail, private RAM, sampled CPU, uptime, **Show** and **Minimize**. Double-clicking a preview requests foreground focus. Windows can refuse that request. Minimized, other-desktop or protected windows may have blank or frozen previews. Preview images are not saved or uploaded.

## Compact tiling

1. Select the cards to arrange. Selection includes cards on other pages.
2. Choose the target monitor and keep **Compact sizing** enabled.
3. Select **Auto grid**, **Side by side** or **Stacked** and choose **Tile selected**.

For 12+ clients, Auto grid is usually the useful starting point. For example, 12 clients on a 1920 × 1040 work area use four columns and three rows; 16 use four by four. Layouts use physical outer-window bounds, include title bars/borders and exclude the taskbar. Negative monitor coordinates are supported.

Compact sizing uses `SetWindowPos` with `SWP_NOSENDCHANGING` to skip the ordinary minimum tracking-size negotiation for that placement. It does not change window styles, install hooks or edit FastFlags/game files. Existing clients can be arranged without relaunching them.

Sizes down to 64 × 64 outer pixels were accepted by a live client during development. This is not a universal minimum or a promise that game UI remains usable. Normal dragging can reapply Roblox's minimum; tile again to restore the compact layout. Fullscreen or clients enforcing their own size can reject a placement.

The manager verifies every target before moving any window, checks stable actual bounds after placement, then rechecks the batch. If placement fails, it reports the error and attempts to restore the previous layout for the selection. It does not continually fight later window changes.

## Other controls

- **Cascade selected** deliberately overlaps windows with an offset.
- **Undo arrangement** restores the latest captured positions, compact sizes and minimized/maximized states. Undo lasts only while this overview remains open.
- **Columns** changes the preview-card grid, not the game layout.
- Card arrows change the tiling order without changing account groups.
- **Pause previews** releases thumbnail resources; **Keep on top** affects only the overview.

Your main is included if its card is checked; clear that checkbox to leave its window alone. Protected-main performance settings do not exclude it from explicit window actions.

Window operations validate process image, Windows session, creation time and window ownership. A stale target is refused rather than replaced with an unrelated process. Refresh the monitor selector after display changes. Closing the overview leaves games running; an in-progress arrangement is cancelled and requests restoration.
