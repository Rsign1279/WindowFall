# WindowFall Pilot

Tell your Windows PC what to do in plain words. Pilot reads the window in front, then clicks, types and opens apps for you, using a model that runs on your own computer.

It is an independent open-source project, written for WindowFall. It is not connected to OpenAI or its Skydive feature.

## Install

You need 64-bit Windows 10 or 11 and [Ollama](https://ollama.com) with a model that can read images. From the WindowFall folder, in a normal PowerShell window:

```powershell
powershell -ExecutionPolicy Bypass -File .\ods\pilot\install.ps1
```

The installer builds the app from this source with the C# compiler that is part of Windows. It downloads nothing and needs no administrator rights. Add `-Uninstall` to remove everything.

## Use

Open Pilot, then type a task or press the microphone for Windows voice typing. The bottom of the window shows the shortcut that stops Pilot at once. It is normally `Ctrl+Alt+X`; if another app uses that, Pilot picks a free one. `Ctrl+Alt+Space` normally shows and hides the window.

If you move the mouse, Pilot waits until you are done.

## What it asks first

These rules are in [Policy.cs](src/Policy.cs), not left to the model:

| Step | What happens |
|---|---|
| Reading, scrolling, opening apps, ordinary clicks and typing | Runs |
| Commands, or typing in a terminal | Asks, and shows the full command |
| Buttons such as Send, Buy, Delete, Install, Accept or Sign in | Asks |
| Changing Windows settings, replacing text you wrote, or opening a web address you did not name | Asks |
| Password fields and card numbers | Refuses. You do this part |
| Its own window and shortcuts | Never touched |

**Ask me before every step** in Settings makes it ask for everything.

The rules judge a button by its name and app, so a harmless-looking button that does something serious can still get through. Watch it when the result matters, and do not leave it alone with accounts or money. Text on a web page can also try to give the model instructions. Pilot tells the model to ignore them, and the rules above apply either way.

## Models

Pilot picks a model for you, and you can change it in Settings. These are the results for 12 next-step decisions on an RTX 5070 with 12 GB ([bench.py](tests/bench.py)):

| Model | Right | Time per step |
|---|---|---|
| `bonsai-2:27b-q2_0` | 11 of 12 | 1.5 s |
| `gemma4:12b-it-q4_K_M` | 8 of 12 | 0.8 s |
| `qwen3.5:9b-q4_K_M` | 6 of 12 | 0.8 s |
| `gemma4:26b-a4b-it-qat` | 5 of 12 | 1.3 s |

This is a small test, and only shows which model to try first.

Pilot also works with any OpenAI-compatible server, including the gateway of a full WindowFall install. What Pilot reads on screen goes to that server, so the window always shows whether the model is on your PC. Servers on other computers must use https.

## Limits

- It cannot control programs that run as administrator, or Windows permission prompts.
- It handles one task at a time, for up to 40 steps.
- Local models make mistakes. Pilot reports what it saw and stops when a step keeps failing.

## Develop

```powershell
powershell -ExecutionPolicy Bypass -File .\ods\pilot\build.ps1 -Test
```

This checks the safety rules, then moves the real mouse and types in a small test window.
