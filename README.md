<p align="center"><img src="Brand/icon.png" width="120" alt="Otag"></p>

# Otag

A voice assistant that works on your Mac. Talk to it and it clicks, types, scrolls and draws. Hand it a
job and it does it in the background while you go on.

It listens from the moment you open it, in English, or in Turkish with English terms mixed in, and runs on your own
[Claude Code](https://code.claude.com) sign-in.

> **Early prototype.** It makes mistakes, and it acts on your screen without asking first. Read
> [Before you use it](#before-you-use-it).

## What it does

- **Works in your apps.** "Teams'i aç", "sidebar'ı aşağı kaydır", "bunu aç" or "cursor'uma bak" with the mouse on something.
  It reads the names of controls through macOS Accessibility instead of taking screenshots, which is
  what makes it quick. It takes a picture only when the names are not enough.
- **Does jobs in the background.** Mail, files, web research and anything else your Claude connectors
  and skills reach. A panel shows what each job is doing. Claude Code's auto mode lets harmless steps
  run; what a service sends, shares, deletes or pays asks first, right under the orb. Click, or say
  "evet gönder" or "gönderme".
- **Answers questions.** "MR'ın durumu ne" is looked up out of sight and answered in a sentence.
- **Looks through the camera.** Hold up a recipe or a letter and say "şuna bir bak". The camera opens at
  once and takes a look by itself when something is steady and sharp, tells you when to come closer, and closes
  as soon as it answers. It watches on your Mac; at most five still pictures go to Claude.
- **Learns your words.** Say once what "master session" means and it knows for good. You can see, change
  and delete what it knows in its window.
- **Scrolls until you say stop.** "Aşağı kaydır", then "daha hızlı", "yavaş", "dur".
- **Draws by hand.** "Gönder düğmesi nerede, göster" circles it. "Ekrana yılbaşı ağacı çiz" draws a
  Christmas tree, stroke by stroke. It can put the drawing into a chat or save it as a PNG file.
- **Puts things on the screen.** Text you can edit and copy, checklists, tables, choices, timers.
- **Remembers.** Its own window shows the day as it went, the jobs with their results, and what you saved.
  "Bunu kaydedelim" keeps text or a drawing there, unless you name another place.
- **Arranges windows and desktops.** "Chrome'u sola yasla", "masaüstü 2'ye geç".
- **Set up your way.** The size of the orb, the language, and the Claude model and how much it thinks,
  separately for talking and for background jobs.
- **Hears you over a video.** It takes the speakers' sound out of the microphone.

## Install

You need a Mac with Apple silicon, macOS 26 or later, the command line tools (`xcode-select --install`, they
bring the Python it needs), and [Claude Code](https://code.claude.com), signed in and up to date
(`claude update`).

```bash
git clone https://github.com/baygut/otag.git
cd otag
./setup.sh
open Otag.app
```

The first setup takes a few minutes and downloads the speech model (about 1.6 GB). To update later:
`git pull && ./build.sh`, then open it again. Without a signing certificate of your own, macOS may ask for the
permissions again after an update.

macOS asks for Accessibility and Microphone, and for Screen Recording and Camera the first time it needs them.
Put names and terms it should spell right in `words.txt`.

| To | Do this |
|---|---|
| Talk | Just talk; a pause ends the sentence |
| Type instead | Control+Option+Space |
| Stop | Say "dur", or press Escape |
| Approve or decline | The buttons under the orb, or "onaylıyorum" / "gönderme" |
| Pause listening | Click the orb, say "dinlemeyi duraklat", or use the menu bar. This closes the microphone and gives the Mac its normal sound back |
| See the jobs | Jobs in the window, or say "görevleri göster" |
| Move the orb | Hold it for a moment and drag. Corners and edges pull it in gently |
| Open the window | Say "Otag'ı aç", or use the menu bar |
| Change language, model or orb size | Settings in the window |
| Remove drawings | Say "çizimi sil", or press Escape |

## How it works

```
microphone -> macOS speech (live words, pauses) + Whisper (final text), both on the Mac
           -> Claude, with the names of the controls in the front window
           -> one command per line, each run the moment it is written
```

| File | What |
|---|---|
| `Listener.swift`, `Whisper.swift`, `whisper_server.py` | Hearing: pauses, echo, two recognizers and which one to trust |
| `Screen.swift`, `Actions.swift`, `Windows.swift` | Reading the screen, mouse and keyboard, windows and desktops |
| `Brain.swift`, `Agent.swift` | The Claude process, its commands, and the loop that runs them |
| `Workers.swift`, `Skills.swift`, `Approval.swift`, `Verdict.swift` | Background jobs, connectors, skills and approvals |
| `Glide.swift` | Scrolling that flows until told to stop |
| `Ink.swift` | The hand-drawn pen |
| `Camera.swift` | Looking at what you hold up |
| `Store.swift`, `Services.swift`, `Settings.swift`, `Home.swift` | What it remembers, what it can reach, what you chose, and the window that shows it |
| `Hud.swift`, `Orb.swift`, `Carry.swift`, `Markdown.swift`, `JobPanel.swift`, `Cards.swift`, `Theme.swift` | What you see |
| `main.swift` | Puts it together |

## Before you use it

- **What it does on the screen is not confirmed first.** It can click the wrong thing or send a message
  by mistake. It is told to send only when you say so, but that is an instruction, not a lock.
  It does check that a message has left its box before it says that it was sent.
- **What leaves your Mac.** Sound does not. The text of what it hears, including people talking near you,
  and the contents of the front window go to Claude. Pause it in meetings.
- **Web pages and mails can try to mislead it.** It is told to treat them as data. Background jobs run
  in Claude Code's auto mode, which stops risky steps, and ask before a service sends, shares, deletes or pays.
- **What it remembers** (the conversation, job results, saved things) is a plain file on your Mac, in
  `~/Library/Application Support/Otag`. The end of the conversation goes to Claude again at each start.
  The menu at the top of the timeline deletes the conversation and the job results.
- **A log** of the current run, with what was heard, is in `~/Library/Logs/Otag.log`.
- Pausing media uses a private macOS framework, so a macOS update can break it.
- Usage counts toward your Claude plan. Check that your plan's terms allow it.

## Credits

Fonts: [Inter](https://rsms.me/inter/) and [Space Grotesk](https://github.com/floriankarsten/space-grotesk),
both under the SIL Open Font License (see `Brand/`). Speech: [Whisper](https://github.com/openai/whisper)
through [MLX](https://github.com/ml-explore/mlx-examples).
