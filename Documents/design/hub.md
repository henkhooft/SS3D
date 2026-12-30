# Hub — design document

> Status: deferred

The hub is what lets SS3D be many games with one community. Each server may run its own fork: other rules, other content, another look, even other engine features. Players still have one account, one server list and one place to start from. This doc covers the **hub** itself (called CentCom: accounts, server list, shared bans), and the **launcher** players use to reach it. Settled in a grill with the owner on 2026-12-30.

It replaces nothing today. Until the launcher exists, `main-menu.md` stays the game's front door.

## 1. Design philosophy

**One community, any number of games.** SS13 has lived for decades through forks that disagree with each other. The hub asks a server for a few facts and nothing about its content, so a fork can go as far as it likes without leaving the player base behind.

**Label, don't gate.** Vetting tells players what they are about to run. It doesn't decide which forks may exist. Every restriction in this doc is a short list of things that can be checked against evidence.

**No opinion on speech.** What counts as an acceptable joke, opinion or word is each server's decision. The hub takes no position on it, in listings or in bans.

**No single person can shut a player out everywhere.** Shared moderation goes wrong when one admin's word travels to every server, and the player neither hears of it nor has an answer to it. Making it optional doesn't fix that, because nearly every server would opt in. The protection has to sit in how a name gets onto the list (§8).

**Newcomers need open doors.** Roleplay servers need protection from drive-by griefing, but a new player who meets only locked servers leaves. Both are design problems for the hub (§7).

**The hub can be left.** Players can add other hubs to the launcher (§3). A hub that forks can walk away from has a reason to stay fair.

## 2. Who runs it, and what belongs on it

**Anything descended from SS3D's code may be listed**, however far it has drifted. Unrelated games may not: a player browsing the list should know what kind of game they will find.

**The RE-SS3D maintainers run it at first.** Once about three independent forks are active, it moves to a council that includes people from the forks.

**What a server must provide:** its name, address, player count, fork, the exact build it runs and where to get it, whether it needs an account, its entry requirement (§7) and its labels (§4). Everything else is up to the server.

## 3. The launcher

**The launcher is today's main menu, moved out of the game**: the same look, wallpapers and music, with the server list, Play locally, basic settings and updates. Starting the game means starting the launcher, and leaving a server returns to it. That keeps `main-menu.md` §1's single front door, where a menu inside every fork would give each one its own ageing copy.

**Join brings the right build.** Clicking Join installs or updates the build that server runs, showing the download size first, then starts it already connecting. Every fork is a complete game, installed beside the others.

**Installed forks** are listed with their size and a remove button. Removing one never deletes maps or settings without asking.

**Play locally** starts the player's own session on any installed fork, by default the last one played. It works offline and never needs an account.

**Other hubs** can be added by address. Their servers appear in the list marked with that hub's name. Each hub has its own accounts and rules, and CentCom doesn't vouch for them.

**Without the launcher**, a game started by itself shows a plain screen with direct connect, Play locally and its own settings.

### Settings

**The launcher changes only what makes sense in every fork:** volumes, window mode, graphics quality and UI scale. These follow the player: a change made anywhere applies everywhere. Each game keeps its own full settings screen, because the launcher can't know a fork's own settings.

**Everything else is kept separately per fork**, including saved characters and other local data, so forks can't damage each other's.

**Hotkeys follow the player where they mean the same thing.** Changes a player made to common actions, such as moving, dropping, throwing and talking, carry over to every fork. Everything else uses the fork's defaults. Where a player's key clashes with one of the fork's own actions, the player's choice wins and the game says which action lost its key. A server never changes a player's keys.

## 4. The server list

**Order:** recent servers first, then by player count, with filters. New and quiet servers get a spot of their own, because sorting by player count alone keeps big servers big. Servers run by the project get no advantage, with the one exception in §7.

**Labels.** A server describes itself in its own words and with a few standard labels: roleplay level, language, 18+, unfiltered chat, and whether it welcomes newcomers. 18+ servers are hidden until the player turns them on.

**Removal** happens for five things only:

1. Malware, or a build that isn't the one that was published.
2. Impersonating another server, fork or person.
3. False server information, including a deliberately wrong label or a faked player count.
4. Organising attacks on other servers, or publishing people's private details.
5. Content that is illegal where the hub is run.

Quality, taste, balance and what people may say are never grounds. Every removal comes with a stated reason and can be appealed to someone who wasn't involved.

## 5. Trusting a fork

A fork's build is a program running on the player's computer, and the hub can't promise that any of them is safe. It can say who made it.

**A reviewed fork** has a known publisher and builds its releases publicly from public source. The badge says exactly that, not "safe". Nobody reads the code of every release.

**An unreviewed fork is still listed.** The launcher shows one warning before that fork's first start. The warning returns if the publisher changes.

**A game never receives the player's sign-in**, only proof of who they are for the server they are joining.

## 6. Accounts

**One account for every server**, signed in to through a platform the player already uses, such as Steam or Discord. The hub never stores passwords. `player-accounts.md` §2 has the reasoning.

**Each server decides whether it needs one.** Browsing doesn't. The list shows which servers do.

**Names are unique** and can be changed about once a month. Like a BYOND ckey, a name means the same person on every server. A permanent ID sits underneath, and bans and saved data follow that.

**Alternate accounts are allowed.** Each platform login belongs to one hub account, and servers aren't told when two accounts look related.

**A server sees** the ID, the name, the account's age and its playtime range (§7). Email addresses and platform logins stay with the hub.

**Characters, jobs, unlocks and progress stay on each server** (`persistence-save.md` §5). Forks differ too much in species, jobs and rules to share them, and it means nothing that happens on one server can cost a player their progress on another.

**The hub can take away hub privileges**, such as listing servers or publishing builds. It can't lock someone out of playing, because that would be a shared ban without §8's safeguards. Sign-in is locked only when an account is stolen or the law requires it.

**Deleting an account** removes its personal data. An active shared ban stays until it expires, and the name stays reserved for a while so nobody can pose as its old owner. Servers are told, and handle their own saved data themselves.

**When the hub is down**, recent servers, direct connect and Play locally still work, and players who signed in recently can still join servers that need an account. Account checks are never skipped, because anyone could then pose as anyone.

## 7. Playtime and newcomers

Medium and high roleplay servers suffer when a wave of new players ignores every rule. Limiting jobs by playtime, as /tg/station does, doesn't stop a crowd of Assistants. A server can therefore ask for some playtime before letting someone in. Those hours have to come from somewhere else, so the hub keeps count.

**The hub keeps one total** per account, across all its servers. It holds no breakdown by server, job or roleplay level. The player sees the exact number; servers see a range (under 2 hours, 2–10, 10–25, over 25). Hours per job stay on each server.

**It is a filter, not proof of good behaviour.** The hub does the counting, one server at a time, with a daily maximum, so idling and dishonest servers gain little. Local sessions don't count.

**A server can require up to about 10 hours.** That stops most drive-by griefing, and job limits can do the rest. Without a maximum, popular servers would compete to be the strictest. A server can raise its requirement quickly during a rush, up to that maximum. A server that uses an invite list instead is labelled invite-only.

**Nobody learns about a requirement by being refused.** Newcomers see the servers they can join first. The rest are listed below with what they need and how far along the player is: *"Opens after 5 hours, you have 2."* Hours on any hub server count towards it.

**Two things keep newcomers from an empty server:**

- **An official beginner server**, always open, which the launcher suggests on first start. This is the one advantage a project-run server gets.
- **Newcomer places.** A populated server with a requirement can still reserve a few places for players below it. A handful can't take over a round, and they learn from people who play well. These servers carry the "welcomes newcomers" label and rank higher for new players.

**Tutorials belong to a game or a server, never the hub**, because roles differ between forks. A server may let a finished tutorial unlock a role sooner. It doesn't count as playtime: it shows that someone knows the controls, not how they behave.

## 8. Shared bans

**Bans are local.** The hub doesn't collect them, show them or let servers look them up, and it doesn't support ban lists run by others. Admins can always talk to each other, but the hub doesn't make a blacklist easy.

**One shared list exists for the few acts that threaten every server:** cheating, attacking servers, publishing private details, credible threats of real-world violence, and evading a shared ban. Evading a single server's ban doesn't count. If it did, an unfair local ban could be turned into a shared one as soon as the player came back.

**Servers report; the hub decides.** Every entry follows the same rules:

- Two hub moderators must agree, neither from the server that reported it.
- The player is told, sees the evidence and can respond **before** it takes effect. The identities of people who reported are protected. The only exception is an emergency block of at most 72 hours, during an ongoing attack.
- Every entry expires, after a year at most.
- An appeal goes to someone who wasn't involved. If it isn't answered within 14 days, the entry lapses.
- The hub publishes how many entries it makes and how many are overturned. It never publishes names.

**Each server chooses** whether to use the list, and is asked during setup rather than opted in quietly. It can block listed players, warn its admins or ignore the list, and make exceptions for individual players.

**A ban blocks entry and deletes nothing.** Progress is still there when it ends. That is how the standard game behaves; a fork can change its own code.

**If there aren't enough moderators to follow these rules, the list stays off.** A griefer costs each server a few minutes. A wrong shared ban costs a player the whole game.

## 9. Order of arrival

Each step is useful without the next:

1. **A public server list** in today's main menu (`main-menu.md` §4).
2. **The launcher**, and forks as separate builds.
3. **Accounts**, then playtime and entry requirements.
4. **Shared bans**, only if servers show a need for them.

## 10. Worked examples

**A — Joining a fork for the first time:**

| Step | What happens | State |
|---|---|---|
| 1 | A player clicks Join on a server running an unreviewed fork | The launcher shows the download size and one warning about its publisher |
| 2 | They accept | The build installs beside their other forks and starts, already connecting |
| 3 | In the lobby, their volume and movement keys are as they left them | The fork's own actions use its defaults |
| 4 | They leave the server | Back in the launcher; the fork stays installed |

**B — A newcomer and a roleplay server:**

| Step | What happens | State |
|---|---|---|
| 1 | A new player opens the launcher | It suggests the beginner server; servers open to them are listed first |
| 2 | They like the look of a server that asks for 5 hours | It says so, and shows they have none yet |
| 3 | It has one newcomer place free | They can join now, or come back once they have the hours |

**C — A moderator with a grudge:**

| Step | What happens | State |
|---|---|---|
| 1 | An admin bans a player over a joke | A local ban; no other server hears of it |
| 2 | The player returns on another account, and the admin reports them for ban evasion | Not grounds: only evading a shared ban counts |
| 3 | The admin reports them for cheating instead | Two uninvolved moderators look at the evidence, and the player answers it first |
| 4 | The evidence doesn't hold up | No entry; the player still plays everywhere else with their progress intact |

**D — The hub goes down:**

| Step | What happens | State |
|---|---|---|
| 1 | A player who signed in yesterday opens the launcher | The public list is missing; recent servers and direct connect work |
| 2 | They join their usual server, which needs an account | Accepted, because they signed in recently |
| 3 | Someone who has never signed in tries the same | Refused, with the reason |

## 11. Integration notes

| Hub element | Touches existing / needed system |
|---|---|
| Account, permanent ID and sign-in | `player-accounts.md` §2, §3 |
| Launcher as the front door, server list, Play locally | `main-menu.md` §1, §4, §6 |
| Leaving or losing a server | `networking.md` §6 |
| Characters, job playtime, unlocks and local bans | `persistence-save.md` §5 |
| Local bans, kicks and notes | `admin-tools.md` §7 |
| Jobs limited by playtime | `lobby.md` §2 |
| Building maps in a local session | `creative-mode.md` §9 |
| Volume categories | `audio.md` §7 |

## 12. Out of scope for this pass

- **Preventing evasion by new accounts.** It costs effort, but it isn't stopped (`player-accounts.md` §5).
- **Tutorials themselves**, including one for the beginner server.
- **How the council is chosen**, and how hub moderators are recruited.
- **The exact label list, hour ranges and daily maximum.**
- **Mods or content packs** loaded into someone else's build. A fork is a complete build.
- **Friends, messages and other social features** in the launcher.
- **Payment or monetisation** of any kind.
