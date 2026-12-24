# WindowFall Pilot

Tell your Windows PC what to do, by typing or talking. Pilot reads the window in front, then clicks, types and opens apps for you while you watch. It thinks with your own Claude subscription.

It is an independent open-source project, written for WindowFall. It is not connected to Anthropic, to OpenAI and its Skydive feature, or to [OsmoDive](https://github.com/shreyvaughn/osmodive), a similar open-source app that is made for the Mac first. No code is taken from any of them.

## Install

You need 64-bit Windows 10 or 11 and [Claude Code](https://claude.com/claude-code). Pilot runs Claude Code in the background, which is how it uses your subscription instead of a paid API key. From the WindowFall folder, in a normal PowerShell window:

```powershell
powershell -ExecutionPolicy Bypass -File .\ods\pilot\install.ps1
```

The installer builds the app from this source with the C# compiler that is part of Windows. The first time, it also downloads the speech engine and model (about 490 MB) from the [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) project on GitHub and checks each file. It needs no administrator rights. Add `-Uninstall` to remove everything.

Open Pilot and choose **Sign in**. You sign in on Claude's own page, and Claude Code keeps the sign-in. Pilot never sees it.

## Use

Hold **right Ctrl** in any app, say what you want, and let go. Pilot listens only while you hold it, or for one request after you click the microphone. To type instead, press `Ctrl+Alt+Space`, which opens the bar at the top of the screen. If another app uses that shortcut, Pilot picks a free one and shows it in its window.

- **Short commands are instant.** "Open Notepad", "scroll down", "keep scrolling", "new tab", "search YouTube for jazz", "type hello", "click Save", "volume 30", "mute", "next song", "close Spotify" and "what time is it" run without Claude, so they use none of your plan and work before you sign in.
- **Find files.** "What are my biggest downloads?" searches the disk itself, so the answer is exact. It reads only names, sizes and dates.
- **Say an app's name your way.** Pilot knows which apps are installed, so "Hermes Agent" opens Hermes and "Grokbot" opens Grok Bot, not a browser tab that mentions them.
- **Point with your mouse.** Say "this" or "here" with the pointer on something. "The window on the left" works too.
- **Get an answer.** Pilot reads its answer aloud when you spoke to it.
- **Watch.** A small bar stays on screen, above your other windows, and follows you to the monitor you use. While Pilot works it shows what Claude is thinking, the current step and the time. Pilot has its own coloured cursor, which glides to each spot and shows the words it types. Your mouse goes back where it was after every click.
- **Take over.** Pilot waits while you use the mouse or keyboard, then continues.
- **Change your mind.** Type or say something while it works, and it adjusts.
- **Stop.** Press `Esc` twice, press Stop, or say "stop".
- **Ask where something is.** Pilot can put a ring and a note on the screen instead of clicking.

Drag the bar to the left, middle or right. Settings has the talk key, the microphone, a switch that hides the bar when it is idle, the Claude model, how fast Pilot moves, its colour, the theme, and standing instructions.

## What it asks first

These rules are in [Policy.cs](src/Policy.cs), not left to the model:

| Step | What happens |
|---|---|
| Reading, scrolling, pointing, opening apps, web searches, ordinary clicks and typing | Runs |
| Commands that only look something up, such as free disk space | Runs |
| Any other command, or typing in a terminal | Asks, and shows the full command |
| Closing a window you asked it to close | Runs. The app still asks about unsaved work |
| Closing anything else | Asks |
| Buttons such as Send, Buy, Delete, Install, Accept or Sign in | Asks |
| Changing Windows settings, dragging files, replacing text you wrote, or opening a web address you did not name | Asks |
| Force-closing apps, stopping parts of Windows, disks, protection, accounts, administrator rights, hidden or scheduled commands | Refuses |
| Password fields and card numbers | Refuses. You do this part |
| Its own window and shortcuts | Never touched |

You approve with the mouse or keyboard. A voice in the room cannot approve a step. **Ask me before every step** in Settings makes it ask for everything.

These rules cannot be turned off.

## Closing it

The X on the window or the bar closes Pilot completely. The task, the microphone, the shortcuts, Claude and any command that is still running end with it. Minimise the window to keep Pilot ready. Press Esc twice to stop a task without closing Pilot.

The rules judge a button by its name and app, so a harmless-looking button that does something serious can still get through. Watch it when the result matters, and do not leave it alone with accounts or money. Text on a web page can also try to give the model instructions. Pilot tells the model to ignore them, and the rules above apply either way.

## What leaves your PC

- The names, text and sometimes a picture of the window Pilot works in go to Claude, under your Claude account's terms. Text in password fields is never read, but it can show in a picture if the app displays it.
- Your voice stays on your PC. It is turned into text there, and is never saved. Only the text goes to Claude.
- Your task history and settings stay in `%LOCALAPPDATA%\WindowFall Pilot`.

Every task counts towards your Claude plan's limits. Haiku uses the least, but it was wrong far more often than Sonnet and Opus in our tests.

## Limits

- It cannot control programs that run as administrator, or Windows permission prompts.
- It handles one task at a time.
- Hands-free is off unless you turn it on in Settings. It then hears everyone in the room, but only acts on requests that start with "Pilot". It ends after 5 quiet minutes and when you lock the PC.
- It understands English only. Speech recognition uses about 700 MB of memory while Pilot runs.
- An app in exclusive full screen, such as some games, covers the bar.
- When Claude sends nothing for 20 seconds, Pilot starts over once with what was already done, then says so.
- Claude makes mistakes. Pilot reports what it saw and stops when it keeps going in circles.

## Speech

Speech recognition runs on the processor with [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) (Apache 2.0), NVIDIA's Parakeet Unified English 0.6B model ([NVIDIA Open Model License](https://www.nvidia.com/en-us/agreements/enterprise-software/nvidia-open-model-license/)) and the Silero voice detector (MIT). They are downloaded by the installer and are not part of this repository.

If the microphone Windows uses sends pure silence, for example because its mute button is on, Pilot listens to another one that hears you. You can also pick one in Settings.

## Develop

```powershell
powershell -ExecutionPolicy Bypass -File .\ods\pilot\build.ps1 -Test
```

This checks the safety rules, then clicks and types in a small test window. To run one real task with your Claude account and print every step:

```powershell
& .\ods\pilot\bin\PilotTests.exe run sonnet "Open Calculator and work out 23*19"
```
