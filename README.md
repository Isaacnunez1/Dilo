# Dilo by Noctera

**Hold Ctrl + Win and talk: your words are typed wherever you're writing.**
**Hold Alt + Win and say what to do: Dilo clicks, opens and moves about for you.**
**Hold Shift + Win and talk to Claude from any window: your words are sent to your chat, and you stay where you are.**

Dilo is a dictation and voice-control app for Windows. It has three keys, and they never mix:

- the **dictation key** (Ctrl + Win) only writes. "Go to the store" said with it is a sentence.
- the **command key** (Alt + Win) only does. "Go to Claude, open the QoreBit chat and type hello world" said with
  it is carried out step by step, and nothing is typed unless you say "type …".
- the **send key** (Shift + Win) talks to your AI chat. Working in another app, on another monitor, hold it and say
  what you want done. Dilo brings Claude up, writes your words in the chat that's open (or the one you named in
  **Your keys**), sends them, and puts you back in the window you were in. If Claude isn't open, or its message box
  can't be found, nothing is typed anywhere and your words are kept in the transcript. "Tell Claude to …" said with
  the command key, or hands-free, does the same. It can be pointed at another app, left unsent for you to read
  over, or switched off.

One exception, because it's an answer to something Dilo is showing: while numbers are on the screen (or the window
switcher is open), "five", "hide numbers" or "next" is taken with either key, and never typed.

 Speech recognition runs on your own PC: what you say never leaves it,
and once the voice engine is downloaded it works without the internet.

## Installing it

1. Download **Dilo-Setup-….exe** (under Assets) from the [latest release](https://github.com/Isaacnunez1/Dilo/releases/latest).
2. Run it. Windows may show a blue "Windows protected your PC" box, because Dilo's installer isn't signed with a
   paid certificate yet: choose **More info**, then **Run anyway**. Windows then asks once for permission to
   install ("Do you want to allow this app to make changes?"): choose **Yes**. Dilo needs that once, so that
   your keys also work in apps that run as administrator; after that it never asks again, not for updates either.
3. Dilo opens with a **Get started** card: press **Download** (Dilo's voice, once), then hold Ctrl + Win and say a
   sentence. That's it. After that Dilo keeps itself up to date.

## Using it

1. Install Dilo. It sits in the tray by the clock (behind the ^ arrow on Windows 11) and can start with Windows
   (Options). Closing its window doesn't stop it.
2. The first time, pick a voice and download it (once). Both run on any Windows PC's processor: no graphics
   card, no account, no internet once downloaded.
   - **Dilo Sharp** (482 MB): the most accurate, with punctuation and capitals. Recommended. Built on Parakeet,
     an open model by NVIDIA (no NVIDIA card needed).
   - **Dilo Light** (209 MB): lighter on memory, a little less accurate. Built on Whisper, an open model by
     OpenAI (no OpenAI account needed).

   "Compare them on your voice" records 8 seconds and shows what each voice wrote and how long it took.
3. Click where you want to write, hold **Ctrl + Win**, talk, and let go.
   - A small pill at the top of the screen shows your words as you say them. Each finished phrase is cleaned up
     by your AI while you keep talking, so long dictations are ready as soon as you let go.
   - The pill sits at the top middle of the screen by default, out of the way of chat boxes (Options: top
     middle, top right or bottom middle). After typing it briefly says "Typed" (or how many words were fixed)
     with **Change**: click it, then any word, to see what else it could be and change it where you typed.
     Dilo learns from that: next time it puts your choice in by itself, and tells your AI.

### It learns from you

Fix a word Dilo got wrong and it gets it right next time. Two ways, and both teach it:

- click **Change** in the pill and pick the word, or
- just correct it by hand where it was typed, the way you always would: retype "core bit" as "QoreBit", give
  "claude" its capital. For a few minutes after typing, Dilo looks at the box you're writing in (on this PC only),
  sees which word you put right, and learns it. It learns names and terms it misheard, not changes of mind: a
  reworded sentence ("great" to "fine"), a number, "increase" to "decrease" or "their" to "there" teach it nothing.
  When what it wrote is an everyday word ("cloud" for "Claude"), it doesn't swap it everywhere: your AI is told,
  and changes it only where the sentence is about Claude. Change a word back and Dilo drops that lesson.

What it learned is listed under **Your words**, where any of it can be removed. Switch it off there too.

### What can I say?

Hold the command key and ask **"what can I say?"** (or pick it from the tray menu). A short list appears that fits where
you are: tabs and searching in a browser, typing when the cursor is in a box, moving windows when you have two screens,
and the phrases you taught Dilo yourself. It closes by itself, on a click, or when you press one of Dilo's keys.

### Saved phrases

Things you write again and again (an address, a calendar link, a sign-off, a standard reply) can be saved under a few
words in **Saved phrases**. Hold the dictation key and say only those words ("my address", "insert my calendar link"):
Dilo types the saved text exactly, line breaks and all, without the AI. Inside a sentence the words stay words.
"Scratch that" takes it out again.

### Your week

At the top of the window: the words you wrote by voice in the last seven days, the time that saved against typing them
(at 40 words a minute), the commands Dilo carried out, and how many days in a row you've used it. Counted on this PC,
in numbers only (tally.json): never what you said.

### Apps that run as administrator

Dilo runs with administrator rights itself (the installer asks Windows once, and sets up a task, "\Noctera\Dilo", that
opens Dilo that way without asking each time). So with Afina, Task Manager or an installer in front, your keys work as
they do anywhere: hold to talk, and Dilo types and clicks there too. What Dilo opens for you (an app, a page, a new
browser window) is opened with your own rights, not administrator ones. Dilo is installed in Program Files; your
settings, words, transcript and voice stay in your own AppData\Local\Noctera\Dilo.

Updating from a Dilo before this (0.1.58 or older): press **Restart and update** as usual. Windows asks once for
permission; choose **Yes**. Your settings, start-with-Windows choice and desktop shortcut are kept. If you pinned
Dilo to the taskbar, pin it again.

If Dilo ever runs without those rights (an account that can't get them, or a copy started some other way), this is
what happens instead. While an app that runs as administrator is in front, Windows hides the keyboard
from ordinary programs: a shortcut pressed there used to go to that app instead. A shortcut with an
ordinary key in it (Ctrl + Tab, Ctrl + Space, F9) is still caught there and kept from the app. Windows only tells Dilo
that it was pressed, not when it's let go, so there you **press it once to start and once more to finish** (Esc cancels);
the pill says so. A shortcut of only Ctrl, Alt, Shift and Win (Ctrl + Win) can't be caught there. Dilo can listen and act
elsewhere ("go to Chrome"), but Windows doesn't let it type or click inside such an app.

### It learns how you work

Beyond words, Dilo notices what you do and does it that way next time. All of it stays on this PC, is listed under
**Use your PC by voice** in settings ("What Dilo has learned about how you work"), and can be forgotten there one by one
or switched off.

- **Where your windows go.** Tell it to move an app's window to your other screen a couple of times and it starts
  putting that app's new windows there itself (full size, if that's how you make them).
- **Which one you mean.** If "Claude" is your browser tab more often than the desktop app (you ask for "the other
  Claude" right after, or you keep saying "Claude in Chrome"), "go to Claude" starts going to the tab first.
- **What you meant.** When Dilo doesn't get a command and what you say next works, it remembers the pair. The second
  time, your first way of saying it works too, and Dilo tells you it learned it.

### Editing by voice

These edit what you are writing. Hold the dictation key and say one instead of words to type (the command key
understands them too):

- **"Scratch that"** (or "delete that", or just "delete"): removes what you just dictated.
- **"Delete"** and then the words themselves (**"Delete tomorrow morning"**): takes those words out. Read out what
  Dilo got wrong and it goes. It doesn't have to come back letter for letter: the words in your text that sound most
  like what you said are the ones taken, the nearest to the cursor first. "Remove …", "erase …", "take out …" and
  "get rid of …" work the same, and so does **"Delete the part about the reports"** (the whole sentence that has
  it). If nothing like those words is there, a short "delete …" is not typed: the pill says so and offers **Type it
  instead**. A longer sentence that only starts that way ("Remove the old files from the server") is typed as always.
  And if Dilo takes words out when you meant to write that sentence, say "undo that" and say it again: the second
  time it's typed.
- **"I said Henderson, not Anderson"**, **"Change Monday to Tuesday"**, **"Say files instead of reports"**: puts
  the right words in place of the wrong ones.
- **"Delete the last three words"**, **"…the last sentence"**, **"…the whole paragraph"**, **"Delete everything from
  Monday to Friday"**, **"…everything after Monday"**, **"…the word Monday"**, **"from the highlighted word to Friday"**:
  takes out exactly that part, before or after the cursor, without the AI. Close is enough ("cloud" finds "Claude").
  Say it on its own. If none of the words you name are there, Dilo types what you said; if some are, it tells you
  and types nothing.
- **"Undo that"**: puts back what was there before the last rewrite or deletion, or removes what you just dictated.
- **"New line"**, **"New paragraph"** between sentences: line breaks. Near-misses like "no paragraph" or
  "knew line" count too. **"Next two lines"**, **"Next three lines"** go down that many, and **"Skip a line"**
  leaves one empty, for room between thoughts.
- **"Question mark"**, **"Exclamation point"**: the symbol. On its own, it replaces the full stop already there.
  Talking about one ("put a question mark there") stays words.
- **"Press tab"**: presses Tab, to move to the next box.
- **"Delete all"** (or "clear everything", "start over"): empties the box you're writing in.
- **"Press enter"** (or "enter", "hit enter", "send it") on its own presses Enter. End a dictation with
  **"…press enter"** to type the words and then press Enter, such as to send a chat message. Just "enter" after a finished sentence works too, even
  misheard ("hanser", "answer", "hunter"). If one of those is a name you end messages with, add it to **Your words** and
  it's typed.
- **"Make it more formal"**, **"Make it shorter"**, **"Turn it into a list"**, **"Fix the grammar"**,
  **"Capitalize that"**, **"Translate it to Spanish"**… : rewrites the text you
  selected, or what you just dictated, with your AI. The pill offers Undo.
- **Common sense:** with AI clean-up on, your AI also judges whether what you said is meant for Dilo or is words
  to type. "Can you make that a bit shorter" is carried out; "Hey Sam, can you make the report shorter before
  Friday" is typed, and so is "Make it a priority to call the client tomorrow". A misheard command ("no paragraph", "next slide" said on its own, "answer" for "enter") is put right. If a command has nothing to act on, Dilo
  types the words instead.
   - **Esc** while holding cancels. Windows shortcuts like Ctrl + Win + D still work.
   - Phrases are written while you're still talking, so long dictations arrive as fast as short ones.

### Use your PC by voice

Hold the **command key** (Alt + Win) and say it, or turn on **hands-free** (in **Use your PC by voice**, the tray
menu, or say "hands-free") and just talk. The pill shows **Command** with a gold edge while the key is held.

- **Several steps in one go:** "Go to Claude, to the QoreBit chat and type hello world", "Go to Chrome, open a new
  tab and search for blue shoes". Dilo does them in order. If one can't be found it says which, and types nothing.
  Names in **Your words** are put right first, so add the names of your chats and apps there.

- **"Click Send"**, **"Double click …"**, **"Right click …"**: clicks what you name in the window in front: links and
  buttons on web pages, menus, tabs, icons. When several things match, or it's only a near-miss, Dilo numbers them and
  asks instead of guessing.
- **"Show numbers"**, then **"Five"**: numbers what you can click, at most about 40 at a time. A busy screen is shown
  as a few big numbered areas first (its toolbar, its sidebar, parts of the page): say the area, then the number in
  it (**"Go back"** shows the areas again). **"Show links"**, **"Show buttons"**, **"Show boxes"**, **"Show tabs"** number just those; **"Show all numbers"**
  numbers everything at once. **"Show grid"** is for things with no name.
- **"Go to Gmail"**, **"Go to Claude"**: Dilo looks for the name everywhere it could be open: an app's own window and
  the tabs of every browser window, also the tabs that aren't showing. When two things go by the name (the Claude app
  and Claude in a Chrome tab), say it again, or "the other Claude", to switch between them; or say which:
  **"Claude in Chrome"**, **"the Claude app"**.
- **Two browser accounts** (Chrome profiles): **"My personal Gmail"**, **"Claude in my work account"**, **"Go to my work
  account"**, **"A new tab in my personal account"**. If it isn't open there, Dilo opens it in that account. Dilo
  reads which accounts Chrome has from Chrome's own list on this PC; give each the word you'd say for it under
  **Use your PC by voice** in settings. The send key takes these too: set "Send to" to "my personal Claude" and your
  words go to that tab.
- **"Go to Chrome"**, **"Open Calculator"**, **"Open a new Chrome window"**, **"Next window"**, **"Minimize"**,
  **"Close this window"**.
- **Hold the command key and numbers appear** on everything you can click in the window in front, in any app and on
  any website. Say a number with the key still held and Dilo clicks it; say any other command and the numbers go. On
  a busy screen a few big numbered areas come first: say the area, then hold the key again and say the number.
  Switch it off under **Use your PC by voice** if you'd rather only see numbers after "show numbers".
- **"Move it to the other monitor"** (or "screen"): the window in front goes to your other screen, in the same place
  and shape; one that filled its screen fills the new one. Then **"Maximize it"** or **"Minimize it"**. With more than
  two screens: "the left monitor", "the right one", "monitor two", "the main screen". "Move Chrome to the other
  monitor" moves that window. In one breath: "Open Notepad, move it to the other monitor and maximize it".
- **"Open alt tab"** or **"Show windows"**: opens the Alt + Tab switcher and leaves it open, with no key held. Then
  **"Next"** / **"Go forward"**, **"Back"** / **"Go backward"** (also **"Next three times"**), and **"Select"** to switch.
  **"Cancel"** closes it. A way to get to any window when its name isn't being heard right.
- With AI clean-up on, a command Dilo can't place by itself goes to your AI with the names of the open windows and of
  what's on the screen, and it answers with one of Dilo's own commands: **"Bring up my email"**, **"Click the sign-up
  thing"**. It can only pick from that list, and it can't make Dilo type, press keys, delete or close anything you
  didn't ask for.
- **"Go to youtube.com"**, **"Google blue shoes"**, **"New tab"**, **"Next tab"**, **"Go back"**, **"Refresh"**.
- **"Scroll down"**, **"Scroll up a little"**, **"Go to the top"**, **"Press down five times"**, **"Press control S"**.
- **"More"** or **"Again"** right after does the last scroll, key press or click once more ("two more times", "a
  little more"); **"The other way"** scrolls back.
- **"Keep scrolling down"** (or "keep going" after a scroll): the page moves by itself, so nothing has to be said
  over and over. Stop it by tapping your command key, pressing Esc, clicking, or saying "stop". "Faster" and
  "slower" change its speed.
- **"Go to the Dilo app chat and type hello"**, then **"Enter"**.

Hands-free shows that it hears you: the pill says "hearing you…" while you talk, then what it heard and what it made
of it ("✓ Go to Chrome", or "Not a command: …"). A command said with a pause in the middle ("Go to" … "Chrome") is
still one command, and right after a command its next step can follow on its own ("to the QoreBit chat", "and type
hello"). With AI clean-up on, an order put in words Dilo doesn't know ("pull up the thing I had open") goes to your AI.

**Hands-free doesn't act on talk that isn't for it.** With the microphone always on it also hears colleagues, phone
calls and videos, so when nobody has been talking to Dilo for half a minute it only takes a plain order: "scroll
down", "go to Chrome", "click Settings", "open Excel", "type …". "Close enough", "open the door for him", "I'll send it
tomorrow" and "go to the store later" do nothing, and stay on your PC (they are never passed to your AI). Things
that could lose work said in passing ("delete that", "close it", "send it", "undo") wait too, and so does a click
on a button that sends, deletes or pays ("click Send", "click Delete"). To say anything, any
way you like: start with **"Dilo, …"**, or say it right after another command, or use the command key, where every
way of putting it counts. When Dilo holds back, the pill says so: *For Dilo? Say "Dilo" first.*

The command key never types what it couldn't do: it tells you in the pill. It writes only after **"Type …"**. Hands-free, it
only types after **"Type …"** or **"Start typing"** (until **"Stop typing"**); everything else that isn't a command is
dropped. Listening happens on your PC, and the pill shows whenever the microphone is on. **"Go to sleep"** / **"Wake up"**
pauses it; **"Stop listening"** closes the microphone. Say "Dilo, …" to ask in your own words, through your AI.

Windows doesn't let any app control its password and permission prompts, Dilo included.

### AI clean-up (your own AI)

In **AI clean-up**, pick Claude or ChatGPT. Dilo uses your own sign-in through the official free apps
(Claude Code, or Codex for ChatGPT); Dilo installs Claude Code for you and opens the sign-in in your browser.
**Which account:** at first Dilo uses the account Claude Code (or Codex) is signed in to on your PC, which is
separate from the Claude or ChatGPT app's own sign-in, and shows its email. Under **Account**, **Add another
account** signs in to a different one (say, work instead of personal), kept in its own folder; pick the one
Dilo should use, or remove one you added.

**Which model:** Claude Haiku, unless you pick Sonnet, Opus or Fable under **Model**. The bigger ones are slower and
use more of your plan. Dilo shows the exact version once the model has answered. ChatGPT uses whichever model Codex is set to.

Before each dictation is typed, your AI fixes the words the voice engine misheard, judging by the sentence, the
app you're in, the text just before the cursor and your own words. It never rephrases. Dilo waits a few
seconds for it (3 for Haiku, 5 for the bigger models, 6 when it sounds like a request) and otherwise types its own version. Claude stays ready in the background, so it usually
answers in about a second.

**Your words** are names, brands and terms Dilo always spells right, even with the AI off (a sound-alike match
on your PC: "core bit" → "QoreBit", "noktera" → "Noctera"; your AI catches the harder ones, like "no terra").

**Transcript** keeps everything you've said, folded away until you press Show all (it remembers whether you
left it open). Each dictation folds to one line; click one to open it and see what was heard before the clean-up.
Archive tucks one away, Delete removes it, and Save to a file keeps them wherever you like.

Each person's setup (engine, the two keys, microphone, transcript) stays on their own PC, in
`%LOCALAPPDATA%\Noctera\Dilo`. Nothing is shared or uploaded. Your voice never leaves your PC; with AI clean-up on,
the written text (and, if you allow it, where you're writing) goes to your own AI account, as when you use it yourself.

### AI usage

The **AI usage** card shows the tokens Dilo's clean-up and rewrites used from your AI account today, this week
and this month, and how many AI calls that was (one per dictation, about 3.5k tokens each, mostly Dilo's rules
that Claude keeps from call to call). It also shows how much of your plan's limits are used (the next few hours,
this week), as Claude Code or Codex reports them for the whole account; checking uses no tokens. Under
each total is the amount in dollars at API prices, as Claude Code estimates it; a plan isn't charged per call. Counts are kept on your PC only
(`usage.json`), and **Reset counts** starts again from zero.

### Updating

**Check for updates** is pinned to the top of Dilo's window, and in the menu of its icon by the clock. It downloads
the newest version and asks you to restart; press **Restart and update** and Dilo closes, updates and opens again.

### Tips

Now and then, after a dictation or a command, the pill mentions one thing Dilo can do that you haven't tried yet
(someone who only dictates hears about the command key; someone who scrolls a lot hears about "more"). Each tip is
shown once, never more than one a day, and never over something you're in the middle of. **Options › A tip now and
then** switches them off.

### Going back

- **"Take me back"** (or "go back to where I was"): the window you were in before your last command. Say it again
  and you're back the other way.
- **"Put it back"** (or "undo that", right after): a window Dilo just moved, maximized or minimized goes back to
  where and how it was. If Dilo had put it on another screen by itself and you put it back, it takes the hint.

### Good to know

- A shortcut is exactly its keys: with Ctrl + Tab as your command key, Ctrl + Shift + Tab stays the browser's
  "previous tab", and with F9 as a key, Shift + F9 is left to the app.
- Pausing Dilo (tray icon, or Options) gives every key and mouse button back to your apps until you turn it on again.
- A key brushed by accident while you're talking doesn't lose the sentence: what you'd said is typed. (Right at the
  start it still means "this is a Windows shortcut, not for Dilo", and Dilo steps aside.)
- "Close Claude", with Claude showing in a browser window, closes that tab only. Closing never goes by a name that
  merely sounds like an app's.
- Dilo runs with administrator rights so that it can type into apps that do too (Afina is one). A copy of Dilo
  without those rights copies the text there and tells you to press Ctrl + V.
- Dilo types through the clipboard and then puts back what you had copied. Its text is kept out of Windows'
  clipboard history.
- All three keys can be changed in **Your keys**: the dictation key to Right Alt, Right Ctrl or F8, the command key
  to Ctrl + Alt, Right Ctrl, F9 or the mouse's middle button, or record your own for any of them (Ctrl + Shift +
  Space, Alt + F9, Caps Lock…). They can't be the same keys.
- A mouse button can be a shortcut: the middle button (the wheel) or a side button, alone or with Ctrl, Shift,
  Alt or Win. Hold it to talk; a quick click still works as a click.
- The pill shows Dilo's messages whole, on as many lines as they need, and keeps them up long enough to read.
- After each update, a small window says in a few lines what changed.

## What's next

- The aim: Dilo that sees what you're working on and gets ahead of you, so what you mean comes out before
  you've finished saying it.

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
