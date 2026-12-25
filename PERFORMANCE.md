# Performance profiles

Select accounts and open **Performance**. Profiles are saved independently per account. Mark your main as protected before applying options to alts; protected mains are skipped in bulk edits. Changes apply to positively tracked clients launched during this manager session.

## FPS launch targets

An FPS target temporarily stages Roblox's shared settings file during a serialized launch and then restores it. Per-account targets are stored separately, but independent FPS behavior between running clients is experimental. A client version may ignore or reread the shared value. The manager does not claim a verified live per-process FPS limiter.

Pending launch changes are journaled for recovery. The performance dialog can restore supported pre-manager FPS settings. Close Roblox before that restoration.

## Resident RAM

RAM profiles request a ceiling on total working-set memory, including shared pages. The manager checks the policy every two seconds and reapplies it if replaced. Read the status beneath the account for whether Windows accepted the policy or returned a failure.

This does not cap private committed memory, virtual address space, VRAM or total system memory. The account row shows private resident RAM, with total working set separately; Task Manager columns may represent different counters. Low resident limits can cause paging and stutter.

## Optional CPU reduction through BES

This source-only repository supplies no BES executable or binary archive. Install BES separately from its [official project](https://mion.yosei.fi/BES/), then select it through **Performance → Choose BES.exe…**.

CPU reduction requests remove a configured fraction of a client's available process CPU time; they are not a percentage cap on the whole machine's CPU. New launches get a startup grace period. Requests are PID-specific, and actual throttling must be confirmed in BES. Windows or Roblox may refuse access.

**Use default BES path** selects `Tools/BES/BES.exe` alongside the manager if you supplied it locally. That default location is checked against the supported BES 1.7.10 executable hash. A chosen external path is a tool you supply and trust yourself. Tool binaries are ignored by Git.

## Cleanup

The manager attempts to restore tracked RAM policy and clear its BES limits on normal exit. Existing Roblox clients stay running, and BES may remain in the system tray. An interrupted or forced exit can require manual cleanup. Protecting a main prevents RAM/CPU limiting on that account; configure it alone to change protection.
