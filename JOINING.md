# Joining games and servers

Select the accounts to launch, then choose a destination in the main window. The queue launches them sequentially using the selected delay. Cancel stops pending launches and leaves clients already launched running.

## Public games and specific servers

Choose **Game / private link** and enter a numeric Place ID or an official Roblox game link. To target a particular public server, enter its server Job ID in the optional field. Leave it empty to request a public game normally.

## Private servers

Paste a full Roblox private-server invite or a supported short server-share link into the same field. The manager resolves the invite through Roblox and requests that private destination. It does not silently fall back to a public game when an invite cannot be resolved.

The account still needs permission to join. Expired/revoked links, account restrictions or a Roblox challenge can require manual action. Private invite values are not stored in the account vault or performance settings; reconnect retains the current destination only in memory.

## Follow a username

Choose **Follow player**, enter an exact Roblox username or select a saved username, then launch the selected accounts. Display names are not usernames. Roblox privacy rules, follow permissions, server availability and player state still apply.

## Tracking

A client is associated with an account only after the manager matches its unique launch tracker and verifies its process identity. Unknown launches are reported as untracked. Reopening the manager does not automatically adopt old clients for per-account resource limits or reconnect. Existing visible windows are still available in the separate Window manager.
