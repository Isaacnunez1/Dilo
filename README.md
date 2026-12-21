# Dilo by Noctera

**Hold Ctrl + Win, talk, let go. Your words are typed wherever you're writing.**

Dilo is a dictation app for Windows. Speech recognition runs on your own PC: what you say never leaves it,
and once the voice engine is downloaded it works without the internet.

## Using it

1. Install Dilo. It sits in the tray by the clock and starts with Windows.
2. The first time, pick a voice engine and download it (once):
   - **Parakeet** (NVIDIA, 482 MB): the sharpest, with punctuation and capitals. Recommended.
   - **Whisper Base** (OpenAI, 209 MB): lighter on memory, a little less accurate.

   "Compare them on your voice" records 8 seconds and shows what each engine wrote and how long it took.
3. Click where you want to write, hold **Ctrl + Win**, talk, and let go.
   - A small pill at the foot of the screen shows Dilo listening, then writing.
   - **Esc** while holding cancels. Windows shortcuts like Ctrl + Win + D still work.
   - Phrases are written while you're still talking, so long dictations arrive as fast as short ones.

Each person's setup (engine, talk key, microphone, recent dictations) stays on their own PC, in
`%LOCALAPPDATA%\Noctera\Dilo`. Nothing is shared or uploaded.

### Good to know

- Windows doesn't let ordinary apps type into apps running as administrator (Afina is one). There, Dilo copies
  the text and tells you to press Ctrl + V.
- Dilo types through the clipboard and then puts back what you had copied. Its text is kept out of Windows'
  clipboard history.
- The talk key can also be Right Alt, Right Ctrl, F8, or your own shortcut: press Record in Talk key and hold
  the keys you want together (Ctrl + Shift + Space, Alt + F9, Caps Lock…).

## What's next

- **Phase 2:** fixing misheard words from context, with the AI each person connects through their own
  Claude or ChatGPT sign-in; a personal dictionary; awareness of which app you're in.
- **Phase 3:** live words in the pill, revising as you speak, with alternatives on click.
- **Phase 4:** learning from your corrections, and voice commands ("scratch that", "make it more formal").

## Building

```
dotnet test tests/Dilo.Core.Tests
dotnet build src/Dilo.App
```

`src/Dilo.Core` (speech, voice detection, text, settings, updates) builds and tests on any OS; set
`DILO_TEST_ARCHIVES` to a folder with the engine downloads to test the real engines. `src/Dilo.App` is the
Windows app (WPF). CI on Windows runs the tests, hears real speech with each engine, dictates into a real
window with Ctrl + Win, builds the installer, installs and uninstalls it, and publishes a release on every push
to `main`. Dilo updates itself from those releases.

Open-source parts and engine licences: [build/third-party/NOTICES.txt](build/third-party/NOTICES.txt).
