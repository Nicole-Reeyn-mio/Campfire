# Campfire

[简体中文](README.md) · [Contributing](CONTRIBUTING.md) · [Speech components](speech/README.md)

Campfire is a Windows desktop companion for Baldur’s Gate 3. Drag the cat to a corner, type or dictate a sentence in Mandarin, and get a short reply in a speech bubble. The interface and dialogue are in Simplified Chinese.

![The Campfire cat wearing a green scarf beside a speech bubble](preview/bubble.png)

**v0.10.0 preview** · Windows x64 · WPF · .NET Framework 4.8

**Watch a step.** Right-click the cat and open **旅伴的打算 · 试走… → 单步回放**. Pick **前方突然被挡住** and scrub the timeline to see when the companion stops. All 15 replays work offline without the game, a controller or a model subscription.

## From battle reviews to a first step

In [v0.4.3](https://github.com/Nicole-Reeyn-mio/Campfire/tree/v0.4.3), the cat could review a battle and offer a comment with permission. The **v0.10.0** update brings together the next nine development milestones.

| Version | Milestone | What you can do |
| --- | --- | --- |
| v0.4.4 | Adventure memory | Keep battle summaries and journal entries separate for each game load. |
| v0.4.5 | Exploration notes | Review skill checks from the Chinese log and dictate notes. |
| v0.4.6 | Draft recovery | Check the original log line and keep your writing after a reload. |
| v0.5.0 | [Separate viewpoints](preview/sight.png) | Compare who each character can see, or wait until the reunion for the companion’s report. |
| v0.6.0 | [Offline practice](preview/practice.png) | Move, attack a practice target or send the cat [scouting](preview/scout.png) on a local board. |
| v0.7.0 | [Route guidance](preview/guide.png) | Check a short route for a party member and compare the landing point after you move. |
| v0.8.0 | [Companion decisions](preview/journey.png) | See the traveler decide whether to wait, approach, explore or share based on their own observations. |
| v0.9.0 | [Conversation styles](preview/company.png) | Switch between quiet and chatty company while keeping the conversation and draft. |
| **v0.10.0** | [Step replays](preview/walk.png) | See how the companion picks a side route or stops when a new obstacle appears. |

**In-game status.** The standard mod is read-only. The [walking experiment](docs/单步行走实验.md) requires a separate installation, a selected companion and a held F7 key. All 25 offline scenarios passed. Character control and stopping distance still need testing in the game.

[Compare versions](https://github.com/Nicole-Reeyn-mio/Campfire/compare/v0.4.3...v0.10.0) · [Test results](docs/验证记录.md) · [Roadmap to v1.0](docs/路线图.md)

## Try it locally

On x64 Windows with .NET Framework 4.8, run these commands in PowerShell from the project directory.

~~~powershell
.\build.ps1
.\Campfire.exe
~~~

The app starts in offline demo mode. It does not listen on launch. Click the cat, type a message and select **试玩** to try a scripted line. Right-click for options. Exit via **退出篝火** before rebuilding.

- **Dictation** uses the Windows Simplified Chinese speech engine by default on a clean installation. For optional CPU-only SenseVoice recognition, close the app and run `.\speech\Setup.ps1` once. This downloads about 172 MB into the project. On restart, click **听写**, wait for the listening indicator and speak. Select **完成** to finish early or **取消** to discard.
- **Astra** requires an installed Codex client with ChatGPT sign-in and GPT-6.3 Astra access. Click **本地试玩** to opt in. Sending uses shared plan allowance. No fallback API key or automatic model substitution is configured.
- **Notes** are written manually under the current user's local app data as plain text. Right-click **旅伴记忆** to edit. Sending a note requires selecting it for the conversation. Audio stays local. Sent text and selected notes are processed online. Automatic sending is off by default.

- **Adventure memory** is under **冒险记忆**. Local plain-text entries are grouped by game load, with a separate section for standalone notes. Reconnecting starts a new page. Automatic capture of anonymous battle summaries is off by default. You can review and confirm one entry for a separate Astra reply. The desktop update works with the existing 1.0.0.3 mod.

- **Exploration checks** in **探索线索** are experimental. With incremental capture enabled, the app keeps up to 12 recent results from supported Chinese log patterns in memory. You choose which ones to save. The app cannot infer dialogue choices, participants or consequences. Dictation in the adventure window only edits a draft. Books with saved checks require v0.4.5 or later.

- **Review and recovery** in v0.4.6 lets you reveal the matching log line locally before saving. Ignoring a candidate keeps your writing. If you reload or the candidate expires, choose **转为独立手记** to keep your own draft and source label separately. Saving still requires a click. The original log line stays out of the saved record and Astra preview.

## Walking trials in v0.10.0

Choose **旅伴的打算 · 试走… → 单步回放** before starting a trip. Scrub through 15 recorded scenarios, including a detour, a curved route, a blocked path, loss of focus and manual takeover. The map shows a synthetic world. Stick values were read from an isolated SDL 2.30.6 controller. The viewer needs no game, native plugin, microphone or subscription.

![A synthetic side route with the stick back at neutral](preview/walk.png)

The standard observer 1.0.0.9 adds four fallback directions to the two straight destinations. It leaves movement to the player. A [separate experimental build](docs/单步行走实验.md) can attempt one short, held-F7 walk with a confirmed second avatar. Choose **只检查，不走** first to check the local connection, camera and selected character without creating a controller. Only a separately authorized walking trial uses the native plugin's two-axis, buttonless virtual device in the game process. The offline loop exercised the controller and packaged Lua against a simulated game. Live input handling, character selection and movement still need verification.

## Two conversation styles in v0.9.0

![Offline comparison of the two conversation styles](preview/company.png)

Click **轻声陪伴** on the bubble to compare the default short replies with **结伴畅聊**, a more conversational style. You can change styles mid-conversation without losing your draft. The offline examples are scripted. Both styles use the same GPT-6.3 Astra model when connected. The app starts in local mode with the quieter style on every launch.

Battle reactions and optional exploration chat start off. Enable each explicitly after connecting to Astra. The quieter style allows up to three proactive attempts per rolling hour by default. The chatty style allows twelve, shared between combat and exploration. Observer 1.0.0.8 can recognize a pause after walking. Coordinates stay in game memory. The desktop sends a brief cue without names, logs or conversation history. **找话聊**, **接这句** and **聊聊这趟** prepare editable drafts. Sending them is a separate action.

## Companion decisions in v0.8.0

![A scripted offline trip with three decisions and zero subscription turns](preview/journey.png)

Right-click the cat and choose **旅伴的打算 · 试走**. The default runs a short, fictional walk entirely on your computer. Select **会合分享** to see the traveler choose a direction, spot someone and return to share the observation. Other scenarios cover blocked ground, danger and waiting.

To ask GPT-6.3 Astra, enable Astra mode on the cat, then choose **Astra 订阅** in this window. Review the input and confirm the request. This uses your Codex allowance even on a fictional trail. A single decision is the default. Enabling **停稳后继续** allows up to three decisions in the quiet style or five in the chatty style. The travel limits are six per rolling hour with a 15% reserve and eighteen with a 5% reserve respectively. Each new decision requires a verified stop. Movement samples never trigger model requests on their own.

With observer 1.0.0.9, **旅伴的打算…** also works from the separate viewpoint of a confirmed second avatar. The only game information shared on opt-in is distance bands, non-party counts from the traveler's view, allowed choices and bounded results from this trip. The player still moves the character. Local tests use synthetic game responses and simulated Codex streams. Live play and real subscription decisions remain unverified. During a confirmed route check, the observer samples the selected character about every 100 ms. A missing or inconsistent path sample can halt further decisions. Automatic walking has only been tested in a synthetic world.

## Route guidance in v0.7.0

![Desktop route preview with synthetic data, showing a 2 m displacement and a 2.16 m path](preview/guide.png)

Observer 1.0.0.6 adds **看路** after a single-player viewpoint comparison. Choose **向我靠近** to approach the host or **分开一点** to move away. The mod asks the game for a short path of up to three metres. You decide whether to start the check, select the member and move them yourself. **收起到黑猫** lets you review the result from the cat's badge.

Two optional settings start off. One requests a distance hint in the game. The other compares how many non-party characters this member could see at the start and on arrival. Incomplete views are reported as unknown. The route stays local and uses no model. Tests cover simulated game responses. Live pathfinding, position checks and the in-game display still need verification.

## Companion practice in v0.6.0

Right-click the cat and choose **旅伴行动 · 本机演练**. Try **看黑猫走一轮** for one simulated approach and attack, or pick a tile and approve each step yourself. Press Esc to stop. Eight local scenarios cover detours, blocked movement, a miss, lost sight, the wrong turn, spent actions and a missing target. The board does not need the game or a subscription.

![The cat plans a short route to a practice target](preview/practice.png)

Switch to **分头探路** to try four scouting scenes. Pick the pines or the creek, or let the cat plan a short route. **探完再回来** sends the cat out and back. A rockfall blocks the path, a nearby enemy stops the trip, and an empty route yields no encounters. The reunion report uses only the cat’s observations while away. **在黑猫上看** shows the simulated report as a desktop bubble.

![The cat plans a route to the creek](preview/scout.png)

The game stays under your control. Observer 1.0.0.5 adds an optional, read-only check after a viewpoint comparison. **核对行动 → 开始核对** watches the selected member for up to two minutes. It can compare a short displacement and one main-hand attack if a battle happens naturally. **收起到黑猫** keeps the check running behind a small badge. Click the badge to review it or right-click to stop and clear it. The check is local and separate from chat. The game integration still needs testing in a live session.

## Separate viewpoints in v0.5.0

Right-click the cat, open **独立视角与本机演练** and select **本机演练**. Six synthetic scenes work offline without a game or an account. Check **会合再听** to hide the companion's view until the two meet. Select **下一幕** twice for a local recap of the companion's earlier observations. **在黑猫上看** shows the synthetic report in a desktop bubble.

To check visibility without fighting a battle, open **主动发言与本机统计 → 试一条气泡与提醒（仅本机）**. The local sample lasts seven seconds, then leaves a clickable **演练回应** badge. It preserves real replies, drafts and usage counters.

![Synthetic comparison of the two viewpoints](preview/sight.png)

Live observation is experimental and requires observer 1.0.0.4 or later. Existing features still work with 1.0.0.3. **核对模组文件** compares the local build with the installed package on demand. It cannot confirm activation in the game. Pick an ordinary party member for a single local comparison, or confirm a second player avatar you created for repeated observations. The observer has no character creation, movement or party controls. Repeated sampling is off by default. Folding the panel into the cat turns off nearby names. A meeting leaves a local indicator.

Only a confirmed avatar can supply a report for Astra. Preview and approve a separate message containing anonymous counts by distance from the companion. The other viewpoint, actor names, log text and notes stay out of that message. Neither the demo nor the temporary party comparison can make a request. The new observer has been tested with simulated game callbacks only.

## Scope and testing

The standalone app works without game files. The optional [read-only observer](docs/安装只读Mod.md) is for Windows single-player testing with BG3 Script Extender v33+. The mod keeps up to 200 events from the most recent battle on disk, including available character and ability names, even when the desktop app is closed. Right-click the cat and choose **最近一战** to review them. Select **读取游戏原文** to request a one-time extract of up to 120 entries loaded by the game UI. Optional incremental capture compares overlapping snapshots with battle events. Both logs stay local.

Local counters track combat transitions. Proactive replies require separate opt-in and use Codex subscription allowance. Players can limit reactions to combat exits. A separate opt-in adds anonymous combat totals to the exit cue. Sharing current party HP and turns with Astra requires separate confirmation for each message. The UI reader returned Simplified Chinese text in a live test and skipped some entries. Detailed action events still need in-game verification. This is an unofficial project. The source is available as a development preview. A license has yet to be chosen.

Run `.\tests\Run.ps1` for offline tests. The speech test requires a Chinese Windows speech recognizer and synthesizer. Add `-CompareSpeech` after configuring the optional extension. The opt-in `-Probe` flag queries account capabilities. **Only use `-Live` if you intend to spend subscription allowance on two real replies.** See [validation notes](docs/验证记录.md) for the limits of these results.
