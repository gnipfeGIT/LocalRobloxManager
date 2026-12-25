# Account and security reports

Do not post `.ROBLOSECURITY` cookies, session values, launch tickets, private-server invites, browser profiles or account data in public issues. Redact identifying details in screenshots and logs.

If the repository's Security tab offers private vulnerability reporting, use it for sensitive findings. Otherwise, open an issue containing only a general description and request a private reporting channel. Do not publish exploit details or credentials while arranging that channel.

The manager protects stored session values with Windows DPAPI for the current user, but holds decrypted values in memory while needed. Launch tickets pass through the normal Windows protocol-launch mechanism and can be visible to software with sufficient local access. Local encryption does not protect a compromised Windows session.

Roblox passwords are entered into Roblox's private sign-in browser; the manager does not save them. Removing a local account does not revoke the Roblox session. If a session is exposed, revoke it through Roblox's account/session controls and sign in again.
