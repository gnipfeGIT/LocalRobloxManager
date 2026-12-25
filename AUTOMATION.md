# Auto reconnect and camera anti-AFK

Select accounts, open **Automation**, enable the desired options and choose **Save & resume**. Both features default to off. Bulk changes skip protected mains; select a main alone to configure it. Launch accounts through this manager session to arm tracking.

## Auto reconnect

- Configurable initial delay: 15–600 seconds.
- Retry limit: 1–20 attempts, with bounded backoff.
- Optional restart after the tracked client process exits.
- Supported native network-loss signals can trigger recovery while a process remains open.

The original public/private/follow destination is retained in memory and reused for recovery. Private-server/follow access must still be valid. Native disconnect signals are read only from a bounded log tail after Windows verifies that the file belongs to the tracked process with the expected creation time. Script output cannot supply a native reconnect signal.

Successful connections cancel pending retries. Teleports receive a grace period. Intentional leaves and blocked/kick/account-related disconnect reasons pause recovery rather than being bypassed. Log-format changes or rotation may prevent detection. Sessions, challenges and permissions can require manual action.

Retry counts reset after a stable connection. Retry exhaustion and restricted disconnects require **Save & resume** or a new manual launch to rearm. Closing a client through the manager stops its automation; closing the Roblox window directly can trigger restart if exit recovery is enabled.

## Camera zoom

The anti-AFK action sends a zoom-in/zoom-out wheel pair at a configurable 1–15 minute interval.

- **Idle foreground:** waits for a configurable 10–600 seconds of PC idle time, verifies the Roblox viewport, briefly brings it forward and moves the cursor, then restores focus/cursor when user activity has not taken over.
- **Background:** requests the same wheel pair without changing focus/cursor. Roblox may ignore background messages.

This is best-effort idle prevention. The camera may move a step if an action is interrupted, clamped or handled by game UI. Sending a wheel pair does not prove that the game's idle timer reset. No typed text is recorded; idle detection uses input timestamps.

## Pause and lifetime

**Pause automation** in the sidebar pauses new reconnects/camera actions. Automation also yields during window arrangement and busy manager operations. The active target and tracking are not persisted across manager restarts; relaunch through the manager to rearm them. Closing the manager stops automation and leaves clients running.
