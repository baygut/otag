# Otag for Windows

The Windows version of [Otag](../README.md): the same voice assistant, written again for Windows. It shares the Mac
app's behaviour, its prompt, its commands and the shape of its memory file, but no code.

> **Not yet used by anybody on a real PC.** It was written on a Mac. On GitHub's Windows machine it builds, passes its
> tests, starts and shows its windows; microphone, camera, clicking and jobs have not been tried there. In the table below
> "compiled" means that nobody has seen that part at work. Testers: start with [TESTING.md](TESTING.md) (in Turkish).

**Why C# and WPF.** Otag needs windows that float over everything, let clicks through and never take the focus; the
names of the controls in other apps; the mouse and keyboard; and Windows' own camera, text recognition and media
controls. .NET reaches all of that directly: UI Automation, transparent windows and the WinRT interfaces come with it, so
the only packages in the app are those that run the speech model. WinUI 3 has no simple way to windows that are clear and
let clicks through, and Electron or Python would need native add-ons for nearly every part. The windows
are built in C# instead of XAML, because then the compiler checks them, also on a Mac where they cannot run.

## Build and test

You need the .NET 10 SDK (LTS). Building works on Windows, macOS and Linux; running needs Windows.

```bash
cd windows
dotnet build Otag.slnx
dotnet test Otag.slnx
./publish.sh             # the build for testers, in artifacts/Otag
```

Two more ways to test:

- `OTAG_TEST_CULTURE=tr-TR dotnet test Otag.slnx` runs the same tests as on a Turkish PC, where 0.5 is written 0,5
  and the small letter of I is ı.
- `OTAG_LIVE=1 dotnet test Otag.Core.Tests` also talks to the real Claude Code with your own sign-in (a few short
  requests to Haiku, and a made-up service that can reach nothing).

On Windows, `Otag.exe --self-check pictures` builds every window and card once with samples, asks Windows for
everything that needs no microphone, camera or sign-in, says what failed, and puts that and pictures of the windows into the
folder `pictures`. `.github/workflows/windows.yml` does all of this on `windows-latest`.

## How it is laid out

| Folder | What |
|---|---|
| `Otag.Core/Words` | What spoken sentences mean: stop, yes and no, camera or pointer, scrolling. Texts in both languages |
| `Otag.Core/Agent` | The loop that runs the model's commands, every command, jobs, cards, approvals, and the conversation |
| `Otag.Core/Assistants` | One small interface for the quick model and one for a job, and behind it Claude Code and Codex |
| `Otag.Core/Hearing` | Finding sentences in sound, the listener, the speech process, the model's download |
| `Otag.Core/Screen` | Turning the tree of a window into the numbered list, keys, places of windows, flowing scrolling |
| `Otag.Core/Camera`, `Drawing`, `Look`, `Memory` | When a look is worth taking; the wavering pen; the orb's motion and Markdown; memory and settings |
| `Otag.Core/Prompts` | What the models are told |
| `Otag.Win/Platform` | Windows itself: UI Automation, input, windows, apps, media, clipboard, hooks |
| `Otag.Win/Speech`, `Camera`, `Ink` | Microphone, Whisper, camera, drawing on the screen |
| `Otag.Win/Hud`, `Home`, `Look` | What you see |
| `Otag.Core.Tests` | The tests, with a made-up PC, camera, microphone, model and Codex |

`Otag.Core` knows nothing about Windows, so all of its rules are tested on any system. Where a rule comes from the Mac
app, the expected results were written by the Mac app's own Swift code (`Fixtures/mac-rules.json`, `mac-memory.json`).

## Where it stands

- **Tested**: the rules behind it have unit tests that pass on a Mac. What touches Windows is compiled only.
- **Compiled**: written against the documentation and compiled. Nobody has seen it work.

| Feature of the Mac app | Here | State |
|---|---|---|
| Orb with five moods that follows the voice | Drawn with WPF, warm orange in a dark ball; not Apple's glass | Tested (motion), compiled (drawing) |
| A click pauses or resumes, holding moves it, corners and edge middles pull, liquid tail | The same | Tested (motion), compiled |
| Answers under the orb, Markdown everywhere, links | The same. Links open web pages only | Tested (reading), compiled |
| Typing instead of talking | Ctrl+Alt+Space. On Turkish keyboards that is also AltGr+Space | Compiled |
| Reads the front window by names | UI Automation instead of Accessibility. Password boxes are never read | Tested (list), compiled |
| Click, double, right click, type, press, set, scroll, drag and drop with "=" | The same; keys are Ctrl instead of Cmd. Does not work in apps that run as administrator | Tested (commands), compiled |
| Opens apps and addresses | From the Start menu's own list, Store apps too, with English names for Windows' own apps. Only web, mail and settings addresses | Tested (names), compiled |
| Windows: left, right, full, next screen... | The same. "fullscreen" presses F11, as Windows has no call for it | Tested (places), compiled |
| Desktops: go to N, new | Different: Windows has no public call. Otag reads the list that Windows keeps and presses Win+Ctrl+arrows | Compiled |
| Pause and play, also in a background tab | Windows' own media controls, a public interface | Compiled |
| Flowing scrolling with faster, slower, up, down, stop, end of page | The same. If a page does not move, whole notches of the wheel are tried, for older apps | Tested, compiled (wheel) |
| Pen: canvas, pen, shade, letters, highlight, underline, circle, arrow; saving, attaching, export | The same; handwriting is Segoe Print. Lines far outside the sheet are cut | Tested (shapes), compiled |
| Cards: text, list, choices, table, timer | The same | Compiled |
| Camera that looks by itself | The same rules; Windows' own text recognition counts letters. No marks on the picture. It opens at the first pause of the sentence, not in the middle of a word | Tested (rules), compiled |
| "Şuna bak" is the camera, "mouse'uma bak" and "bunu aç" are the pointer | The same. The Mac catches the mouse at the word "bunu" live; here the moment is worked out from the place of the word in the sentence | Tested |
| Jobs in the background, approvals by button or full yes, one no is enough | The same | Tested, also with the real Claude Code on a Mac |
| Questions looked up out of sight | The same | Tested |
| Proof that a message was sent before saying so | The same | Tested (rule), compiled |
| Remember and forget, saved things, earlier questions | The same; it can read the Mac app's memory file | Tested |
| Main window: timeline, jobs, saved, what I know, services, settings | The same pages | Compiled |
| Claude or ChatGPT | Both, see below | Claude: tested with the real program on a Mac. ChatGPT: tested against a pretend one |
| Speech in Turkish and English with English terms | Different: one recognizer instead of two, see below | Tested (rules), compiled. Accuracy and speed unknown |
| Hears you over a video | Windows' processing for calls, where the PC has it | Compiled |
| Pausing closes the microphone | The microphone is closed completely | Tested (rule), compiled |
| Follows live words | Different: nothing is recognized before the first pause of about a third of a second. "Dur" is known a moment later than on the Mac | Tested |
| Opening its window from the Dock | Starting Otag again, or the icon next to the clock | Compiled |
| Haptic feedback when the orb snaps | Missing: PCs have no public call for it | |
| Sound of the timer | Windows' own alert sound | Compiled |

## Speech

The choices that were looked at:

- **Windows' own dictation** (`Windows.Media.SpeechRecognition`) sends the sound to Microsoft, needs a packaged app and
  a privacy setting, and stops after ten seconds.
- **The new speech interface in Windows' AI** works on the PC, but is experimental, "not supported for use in production",
  needs a packaged app, and was announced for English only.
- **`System.Speech`** has no Turkish.
- **Whisper through [Whisper.net](https://github.com/sandrohanea/whisper.net)** (MIT, kept up to date) works on the PC
  in both languages and keeps English terms inside Turkish sentences. This is what Otag uses, as on the Mac.

It costs 40 MB in the app and a model that is downloaded at the first start, after a click, from the page of
whisper.cpp's author. The address names one fixed revision and the file is checked against its hash.

| | Size | For |
|---|---|---|
| Quick (`small-q5_1`) | 190 MB | Any PC |
| Accurate (`large-v3-turbo-q5_0`) | 574 MB | Recommended when the graphics card has 3 GB or more; the same model as on the Mac, in a smaller form |

It runs on the graphics card through Vulkan. If that fails or crashes it goes on with the processor and stays there. The
model runs in a process of its own, so that a fault in a driver cannot end Otag. **How fast and how accurate it is on a
PC has not been measured.** The log has the time and the certainty of every sentence.

Names and terms it should spell right go into `words.txt` in Otag's folder, one per line.

Windows may turn down other sounds while a "call" is open. If it does, choose "Do nothing" under Communications in the
sound settings (there is a link in Otag's settings), or turn off "Take out the speakers' sound".

## Claude or ChatGPT

Talking, clicking, drawing, pictures and the camera work with both. Background jobs differ:

| | Claude | ChatGPT |
|---|---|---|
| Through | [Claude Code](https://code.claude.com/docs/en/setup), signed in | [Codex](https://learn.chatgpt.com/docs/codex/cli), signed in with ChatGPT |
| Services | Your claude.ai connectors and the MCP servers of Claude Code | The MCP servers of Codex and the apps connected in ChatGPT. **No claude.ai connectors**, no Codex plugins |
| What runs without asking | What Claude Code's auto mode finds harmless | Web search, and tools whose names plainly only read |
| What asks | Whatever a service sends, posts, shares, deletes, merges or pays | Every other tool, **every command and every change of a file** |

- With ChatGPT it **asks more often**, and more than on the Mac. There, commands may run inside Codex's sandbox. On
  Windows that sandbox comes in several strengths, needs a set-up with administrator rights for the stronger ones, and
  can be missing. So Otag does not rely on it and lets every command ask, whatever is set up.
- A ChatGPT job **may give up** on a command that needs the internet instead of asking.
- "Always allow" choices that you made in Codex itself do not count in Otag.
- If you have an `AGENTS.md` in `~/.codex`, Codex shows it to the model here as well.

The Claude side does not use the Mac app's hook to ask before something is sent, as a hook needs a shell. It uses
permission rules, which hold in auto mode too; this was checked with a made-up service on a Mac, with Claude Code
2.1.335. Whether much older versions know rules of this form has not been checked, so keep Claude Code up to date.

The ChatGPT side was written after Codex's own source (0.180.0) and tested against a pretend server only. One thing to
look at on a real PC: Otag puts its stricter rules for commands into its own folder and tells Codex to trust that folder
for the job. If Codex on Windows did not take that folder for the same one, a command that you once allowed for good in
Codex itself could run without asking.

## Before you use it

- **What it does on the screen is not confirmed first.** It can click the wrong thing.
- **What leaves the PC.** Sound does not. The text of what it hears and the names of the controls in the front window go
  to Claude or ChatGPT, and pictures when it needs to look. Pause it in meetings.
- **Keys.** While Otag does something on the screen it listens for Escape and notices that a key or the mouse was used,
  in order to stop. It does not look at which key, and the rest of the time it does not listen at all.
- **Files.** Everything is in `%LOCALAPPDATA%\Otag`: `memory.json`, `settings.json`, `Pictures`, `Models`, and in `Logs`
  the log of this run and of the one before. The log holds what was heard.
- The app is not signed, so SmartScreen warns when it is started for the first time.

## Known risks

- Little of the Windows layer has been tried. The most likely surprises: how quickly UI Automation reads large web pages,
  whether apps come to the front when they should, the look and place of the windows on scaled or several screens, and
  sound devices that behave in their own way.
- The Windows part of the approval for ChatGPT jobs, see above.
- The orb lives on the main screen only.
- With the processor alone, the accurate speech model may be too slow to be useful.
- Desktops are read from a place in the registry that Microsoft does not document and may change.
