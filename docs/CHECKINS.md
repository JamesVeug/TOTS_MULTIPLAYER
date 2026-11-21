# Check-ins

The log of the 12-hourly scheduled check-ins (the `tots-session-checkin` task) and the sessions they start. Each run looks at the TOTS_Multiplayer sessions that are running, asks any whose context is too long to finish its task and stop, waits for them, then starts a triage session (log triage, backlog priorities, a soak test) and, after it, a session that continues the backlog. Those sessions add their own entries here. Newest entry at the top.

## 2026-11-22 00:01 NZST — scheduled check-in

- Sessions found running: 1 — "MP BUG-71 + A-17: looks and name tags" (`local_57f4643a-a978-4fb3-b122-37fca7e315b5`, created 2026-11-21 23:00 NZST). Every other TOTS_Multiplayer session was idle.
- Measure: context window usage, 63% (629k of 1M tokens) — over 60%, too long.
- Told to stop: that session (message queued behind its current turn).
- Waiting: started at 00:01; re-checking every 15 minutes, at most 4 hours. (Updated below when the wait ends.)
- Sessions started: none yet.
