---
name: trello-ticket-branches
description: Prepare identifiable Trello-linked Git work in labyItems when starting a ticket, creating or resuming a branch or worktree, or adding ticket numbers to card titles. Use the existing Laby automation card number in both the title and branch name.
---

# Trello Ticket Branches

Use the same verified ticket number throughout a piece of work:

| Item | Format | Example |
| --- | --- | --- |
| Trello title | `[ticketId] Original title` | `[312] New display for tabbed views` |
| Git branch | `{ticketId}/{change-description}` | `312/fix-character-review-tabs` |
| PR title | `[ticketId] Change summary` | `[312] Improve character review tabs` |
| PR link to ticket | Stable Trello short URL | `https://trello.com/c/wjkYFwe0` |

Use repository `CyborgAeon/labyItems` and board [Laby automation](https://trello.com/b/UmbW9Vwl/laby-automation), whose board ID is `68f7513d0c487322150af8c5`. Discover the current remote default branch; it is currently `init`, not `main`.

## 1. Resolve the ticket

1. Read the requested card through the authenticated Trello integration. If only a title or number was supplied, search this board and resolve one matching card. Ask a focused question if more than one card could be intended.
2. Verify its board. Retain its long card ID and stable short URL for all later links and mutations.
3. Prefer the positive integer `idShort` as `ticketId`. Some connectors omit that field: then read the number immediately following `/c/{shortLink}/` in the full canonical `url` returned by this fresh card read. For example, `/c/wjkYFwe0/312-new-display` supplies `312`. Verify the short link matches the card. Treat an absent number, conflicting fields, or unexpected URL shape as unresolved.
4. Never allocate numbers from list positions, card counts, or a highest-number-plus-one calculation. Never trust a title prefix or an old pasted URL as the source of the ID. If a new card is needed, create it within the task's authorisation and read the number assigned by Trello.

Trello's numeric card number is unique within a board and can change when a card moves between boards. Its long ID and short link are the durable identity. Stop automatic numbering for a moved card or conflicting prefix and resolve that identity change before proceeding; keep existing branch names intact.

References: [Card fields](https://developer.atlassian.com/cloud/trello/guides/rest-api/object-definitions/#card-object) and [Trello card variables](https://support.atlassian.com/trello/docs/automation-variables/).

## 2. Prepare the title and branch

Use `scripts/plan_ticket.py` for deterministic formatting. Save the fresh card object's JSON to a temporary file outside the repository; do not include credentials. The helper accepts the fields from either a Trello REST card or the connected Trello card reader. It reads data and prints a plan; it does not contact Trello or mutate Git.

From the repository root on macOS:

```sh
python3 docs/skills/trello-ticket-branches/scripts/plan_ticket.py /path/to/card.json --description "fix-character-review-tabs"
```

On Windows, use `py -3` in place of `python3` (or the installed Python 3 command). Git commands below work in either environment. Prefer a file or tool argument for card text; never interpolate an untrusted title into executable shell text.

Use a short description of the actual change. The helper converts it to lowercase ASCII words separated by hyphens, limited to 60 characters. Without `--description`, it derives the description from the card title. It rejects an empty result so the agent can supply meaningful words. Do not prepend `feature/`, `fix/`, an agent name, or a date before the ticket number.

Apply the planned title when the task authorises Trello updates:

- Add `[ticketId] ` once. Preserve the title's wording and punctuation; normalise leading whitespace to one separator after the prefix.
- Leave an already correct title alone; collapse repeated identical leading prefixes.
- Re-read and report a different leading numeric prefix rather than silently replacing it.
- Send only the card's `name` field in the update, then verify the result.
- For a requested board-wide backfill, finish pagination, verify numbers are distinct, and prepare the plan before writing. Use one coordinator, re-read each card before its update, and skip/report conflicts. Update only cards in the requested board and state scope. A rerun must make no changes to already normalised titles.

## 3. Create or resume isolated Git work

1. Read repository guidance and inspect `git status --short`, the current branch, remotes, and `git worktree list`. Preserve existing edits.
2. Fetch the intended remote and discover its default branch, unless the user specified a different base. Inspect remote refs too: a shallow or single-branch clone may not have every remote branch locally.
3. Look for local branches, remote branches, and open PRs beginning with the verified `{ticketId}/`. Prefer continuing the same work over creating a second branch merely because the card title changed.
4. Reuse a branch only when it is the intended continuation and its worktree is not owned by another active agent. If work is independent, use a distinct description under the same ticket number. Never reset, overwrite, or force-push another branch to obtain a name.
5. Validate the proposed name with `git check-ref-format --branch`. Use a separate worktree for independent implementations. Choose an unused worktree path; never clean or delete an existing one to make room.

Example for a new branch after those checks:

```sh
git check-ref-format --branch "312/fix-character-review-tabs"
git worktree add -b "312/fix-character-review-tabs" "../labyItems-312-tabs" "origin/init"
```

Substitute the actual plan and verified base. In a clean, otherwise unused checkout, `git switch -c "312/fix-character-review-tabs" "origin/init"` is also suitable. Inspect an existing branch's relationship to its base before resuming it; do not reset it.

Record the stable card link, branch, worktree, base commit, and active owner in the task handoff or existing job record. Keep one writer per worktree; review agents can inspect without changing it.

## 4. Hand off the result

Keep the branch name for the lifetime of the work, even if the title changes. When PR creation is authorised, push the branch normally and create a PR against the verified base. Include the stable Trello URL, changed behaviour, checks actually run, and remaining platform/device checks. Use `[ticketId]` in the PR title; do not use GitHub issue-closing syntax such as `Closes #312` for a Trello number.

Report the actual title, branch, worktree, and PR URL when available. Distinguish a planned action from a verified write. A completed agent run or an opened PR does not by itself mark the card complete or release the application.
