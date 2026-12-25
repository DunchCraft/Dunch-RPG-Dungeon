# Co-op setup

## What works today
**This computer** (Co-op button, "This computer"): up to four copies of the game on one PC, over 127.0.0.1. No account,
no setup. Tested with two separate copies.

**Online** (Unity Relay, join codes): written, **never connected**. It does nothing until the steps below are done.

## Owner steps for Online
These involve your Unity account, terms and billing, so they are yours to do.

1. In Unity Cloud (cloud.unity.com), open the project this folder is linked to (Unity: Edit > Project Settings > Services).
2. Read and accept any terms it asks for.
3. Turn on **Relay**, and **Lobby** (the session and join-code features use it). Make sure anonymous sign-in is allowed
   under Authentication. Unity moves these pages around; follow the dashboard if it differs.
4. Look at the Relay free allowance and billing settings before sharing codes. In December 2026 it was listed as 50
   average monthly users and 150 GiB of traffic: <https://unity.com/products/gaming-services/pricing>.
5. Build from this folder. Commits blank the cloud project id, so a build from a fresh clone cannot go online.

No API key or password goes into the game: players sign in anonymously.

## First real test (two computers on different networks)
Use two computers: two copies on one PC would sign in as the same anonymous player.

| Check | Expected |
| --- | --- |
| Host: Co-op > Online > Create table | A join code appears |
| Guest: enter the code > Join | Both see the same board; the guest is given a hero |
| Each moves their own hero, then fights | Both screens agree |
| Host takes a road to another zone and back | Both travel; what was killed stays dead |
| Guest turns off their network for 20 s, then on | "Reconnecting", then the same hero |
| Host closes the game | Within about 40 s the guest is told they are the host, and play goes on |

If one fails, keep both `Player.log` files (`%USERPROFILE%\AppData\LocalLow\<company>\<game>\`).

## Not yet verified against the real service
- Signing in, creating a session, and joining by Unity's code.
- Traffic through Relay (DTLS), including the size of a long campaign's room copy.
- The session moving its relay when the player hosting it leaves.
- Rejoining after a drop. The session service may refuse a player it still lists as a member.

## Know before playing
- Anyone with the join code can sit down. Share it only with friends.
- Every player holds a full copy of the table and the others' changes are accepted as sent, so a modified copy of the
  game could alter it. This is fine among friends and not meant for strangers.
