# Campfire

[简体中文](README.md) · [Contributing](CONTRIBUTING.md) · [Speech components](speech/README.md)

A small Windows desktop companion for players who want company on a familiar adventure. Drag the cat to a corner, type or dictate a sentence in Mandarin, and get a short reply in a speech bubble. The interface and dialogue are in Simplified Chinese.

![The Campfire cat wearing a green scarf beside a speech bubble](preview/bubble.png)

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

## Scope and testing

The v0.3 preview has no connection to game state or character controls. No game, mod, or game assets are required. This is an unofficial project. A public release and license decision are pending.

Run `.\tests\Run.ps1` for offline tests. The speech test requires a Chinese Windows speech recognizer and synthesizer. Add `-CompareSpeech` after configuring the optional extension. The opt-in `-Probe` flag queries account capabilities. **Only use `-Live` if you intend to spend subscription allowance on two real replies.** See [validation notes](docs/验证记录.md) for the limits of these results.
