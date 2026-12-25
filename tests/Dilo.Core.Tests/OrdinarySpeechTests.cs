using System.Diagnostics;
using Dilo.Core.Text;
using Xunit;

namespace Dilo.Core.Tests;

/// <summary>
/// What people say all day that is not for the computer: to colleagues, on the phone, in meetings, to the dog. With the
/// microphone always on (hands-free) none of it may close a window, delete, press Enter, open or click anything, or get
/// typed; with the dictation key it's typed as words. The list is the test: a new way of saying a command must not make
/// any of these fire.
/// <para>
/// Hands-free asks <see cref="Commands.Parse"/> with openMic while nobody is plainly talking to Dilo (nothing said to it
/// in the last half minute, no numbers on the screen). The looser words still count with the command key, right after
/// another command, and when said to Dilo by name.
/// </para>
/// </summary>
public class OrdinarySpeechTests
{
    // One thing said per line. A line that starts with # is a heading.
    private const string Said = """
        # One word: answers, fillers, numbers
        Okay.
        Yes.
        No.
        What?
        Right.
        Left.
        Seven.
        Sure.
        Thanks.
        Hello?
        Bye.
        Back.
        Next.
        Stop.
        More.
        Again.
        Enter.
        Down.
        Up.
        Done.
        Cancel.
        Copy.
        Save.
        Cut.
        Paste.
        Sleep.
        Tab.
        Escape.
        Delete.
        Undo.
        Redo.
        Home.
        End.
        Space.
        Top.
        Bottom.
        Forward.
        Refresh.
        Zoom.
        Close.
        Open.
        Exit.
        Quit.
        Hide.
        Select.
        Search.
        New.
        Wait.
        Continue.
        Click.
        Press.
        Type.
        Windows.
        Numbers.
        Grid.
        Switch.
        Mute.
        Snooze.
        Nap.
        Incognito.
        Dictate.
        Send.
        Submit.
        Return.
        Answer.
        Hunter.
        Center.
        Presenter.
        Three.
        Two
        Four?
        Ten.
        Twenty.
        One.
        Zero.
        First.
        Second.
        Third.
        Last.
        Really?
        Seriously.
        Exactly.
        Maybe.
        Never.
        Always.
        Sorry.
        Please.
        Cheers.
        Perfect.
        Great.
        Good.
        Fine.
        Nope.
        Yep.
        Yeah.
        Hmm.
        Well.
        So.
        Anyway.
        Whatever.
        Later.
        Now.
        Here.
        There.
        Why?
        Who?
        When?
        Where?
        How?
        Which?
        Me.
        You.
        Us.
        Them.
        Mine.
        Coffee?
        Lunch?
        Monday.
        Tomorrow.
        Tonight.
        Desktop.
        Private.
        Standby.
        # Two words
        Close enough.
        Another window.
        Other window.
        Close call.
        Close one.
        So close.
        Next week.
        Next time.
        Next question.
        Next slide.
        Next one.
        Next year.
        Next door.
        Next up.
        Next please.
        New rule.
        New phone.
        New guy.
        New car?
        Stop it.
        Stop that.
        Stop there.
        Stop talking.
        More coffee?
        More tea?
        One more.
        No more.
        Much more.
        Select committee.
        Press on.
        Press release.
        Press conference.
        Enter here.
        Tab's on me.
        Open bar.
        Open late.
        Open mic.
        Open house.
        Open door.
        Open season.
        Open wide.
        Open up.
        Save it.
        Save that.
        Save some.
        Copy that.
        Copy me.
        Got it.
        Cut it.
        Cut that.
        Paste it.
        Go away.
        Go ahead.
        Go on.
        Go home.
        Go left.
        Go right.
        Go up.
        Go down.
        Go there.
        Go now.
        Go first.
        Back up.
        Back off.
        Back down.
        Back soon.
        Back then.
        Back home.
        Send it.
        Send that.
        Send help.
        Send him.
        Search me.
        Show me.
        Show time.
        Show off.
        Hide it.
        Hide that.
        Kill it.
        Lose it.
        Drop it.
        Delete that.
        Delete it.
        Erase that.
        Remove it.
        Scratch one.
        Take notes.
        Take five.
        Take that.
        Take it.
        Type two.
        Type A.
        Start over.
        Start again.
        Start now.
        Keep going.
        Keep it.
        Hold on.
        Hang on.
        Come back.
        I'm back.
        Wake up.
        Stand by.
        Standing by.
        Never mind.
        Forget it.
        Not now.
        Not yet.
        Not that.
        Not this.
        This one.
        That one.
        Last one.
        Last time.
        Last week.
        First thing.
        Second thought.
        Number seven.
        Number one.
        Seven please.
        Page two.
        Page three.
        Top shelf.
        Bottom line.
        Bottom drawer.
        Full stop.
        Full house.
        Right there.
        Right here.
        Right now.
        Right away.
        Left turn.
        Double check.
        Double shot.
        Pick one.
        Pick up.
        Choose one.
        Choose wisely.
        Hit it.
        Hit me.
        Push it.
        Push back.
        Tap water.
        Good job.
        Well done.
        Too far.
        Too much.
        Too slow.
        Far enough.
        Slow down.
        Speed up.
        Hurry up.
        Clean slate.
        Blank slate.
        Fair enough.
        Sounds good.
        Of course.
        No way.
        My bad.
        All done.
        All set.
        Almost there.
        Refresh me.
        Zoom call.
        Zoom meeting.
        Minimize risk.
        Maximize profits.
        Switch sides.
        Switch back.
        Switch off.
        Shut up.
        Shut down.
        Get out.
        Sleep well.
        Sleep tight.
        Sleep now.
        Snooze it.
        Mute yourself.
        Ignore me.
        Ignore that.
        Private matter.
        Private party.
        Fresh start.
        The grid.
        The numbers.
        The top.
        The end.
        Main screen.
        Other screen.
        Second monitor.
        Control freak.
        Shift work.
        Alt rock.
        Up top.
        Windows update.
        Bring it.
        Pull over.
        Pull up.
        Run it.
        Run along.
        Load up.
        Start up.
        Fire away.
        Let's go.
        Let's see.
        Let me.
        Let go.
        You there?
        Anyone there?
        Come in.
        Come on.
        After you.
        Over there.
        Over here.
        All yours.
        # Talking about windows, doors, tabs and files with a subject or in the past
        She closed the window.
        He closed the door behind him.
        They closed the deal yesterday.
        I closed the tab by accident.
        We closed the office early on Friday.
        She opened the door for me.
        He opened a new account last week.
        We opened a new office in Austin.
        I opened the file and it was empty.
        She deleted the email before I could read it.
        He deleted that from the report.
        They deleted the whole folder.
        I deleted it already.
        I'll send it tomorrow.
        I'll send it over after lunch.
        We'll send the message once legal signs off.
        She sent it to the wrong person.
        He's going to send it tonight.
        They said they'd send the contract.
        I'll close the window when I leave.
        I'm going to close the account.
        We're going to open a new store.
        I'm going to delete my account.
        I want to go home.
        I need to go to the store.
        I need to send that email today.
        I have to go back to the office.
        I'd like to open an account.
        We need to close this out by Friday.
        We should go back to the old plan.
        You should delete that photo.
        You can close the door now.
        You can go back to work.
        You may go now.
        He went back to the office.
        She went to the store.
        They switched to a new supplier.
        We switched to decaf last year.
        I switched to the other team.
        I copied that from the website.
        She copied me on the email.
        He pasted the wrong link.
        I saved the file on the desktop.
        She saved me a seat.
        He scrolled past it.
        I searched everywhere for it.
        They searched the whole building.
        I typed it up last night.
        She typed the wrong number.
        I clicked on it and nothing happened.
        He clicked the wrong button.
        It didn't click with her.
        We pressed pause on that project.
        She pressed the button twice.
        I hit send too early.
        I minimized the cost as much as I could.
        They maximized their profits.
        The window was open all night.
        The door is closed.
        The tab is still open.
        The file is on the desktop.
        The deal is closed.
        The store is closed on Sundays.
        The meeting was moved to three.
        It's time to go to sleep.
        It's closed.
        It's open.
        That's enough.
        That's the last one.
        That's a new one.
        That's the next step.
        There's a new tab in the spreadsheet.
        There's another window in the kitchen.
        This is the last time.
        This window doesn't open.
        My screen went black.
        My computer went to sleep.
        Don't close the door.
        Don't delete that.
        Don't send it yet.
        Don't press that button.
        Don't go back there.
        Don't open it.
        Don't scroll so fast.
        Don't type anything yet.
        Don't click on that link.
        Never send money to strangers.
        Never go back.
        Do not enter.
        Do not press enter yet.
        # Questions
        Did you close the window?
        Did you send it?
        Did you save the file?
        Did you delete my message?
        Did he go back?
        Did she open it?
        Who opened this file?
        Who closed the door?
        Who sent this?
        What's next?
        What's new?
        What's open today?
        What did you search for?
        What number did you press?
        What window are you talking about?
        Where did you save it?
        Where should I click?
        Where did he go?
        When does the store close?
        When does it open?
        When do they close?
        Why did you delete it?
        Why is the window open?
        How do I close this?
        How do you open this thing?
        How do I go back?
        Should I send it?
        Should I close the door?
        Should we go back?
        Shall I open the window?
        Is the window open?
        Is it closed?
        Is the store open?
        Are they open on Sunday?
        Are you going to send it?
        Are you there?
        Can I open the window?
        Can I close this?
        Can I go now?
        Can we go back to the budget?
        Can he send it today?
        Could she open the door?
        Would you like more coffee?
        Do you want me to send it?
        Do you want to go back?
        Have you sent it?
        Have you opened the attachment?
        Has he closed the deal?
        Was the window open?
        Were they closed?
        May I come in?
        Mind if I open a window?
        # Imperatives said to a person
        Open the door for him.
        Open the door, please.
        Open the window, it's hot in here.
        Open your books to page ten.
        Open the fridge and grab the milk.
        Open your mouth and say ah.
        Open a bottle of wine.
        Open it carefully.
        Open it when you get home.
        Close the door behind you.
        Close the door on your way out.
        Close your eyes.
        Close the deal.
        Close the gap.
        Close the fridge.
        Close it out by Friday.
        Close up shop.
        Shut the door.
        Shut the front door!
        Shut your mouth.
        Shut it down for the night.
        Go to the store later.
        Go to the store and get some milk.
        Go to bed.
        Go back to bed.
        Go back to sleep, it's early.
        Go to your room.
        Go to hell.
        Go to the back of the line.
        Go to the doctor.
        Go to work.
        Go for it.
        Go straight and then turn left.
        Go up the stairs.
        Go down the hall.
        Go down to the lobby.
        Go up to the third floor.
        Go left at the lights.
        Go back the way you came.
        Go back to the start of the meeting.
        Go get some rest.
        Go ask your mother.
        Go on without me.
        Go ahead and eat.
        Go easy on him.
        Left at the lights.
        Take a right at the corner.
        Take me to the airport.
        Take me home.
        Take it easy.
        Take it back to the shop.
        Take that back!
        Take out the trash.
        Take this to the front desk.
        Take a note for the doctor.
        Take a nap if you're tired.
        Search the house.
        Search your feelings.
        Search his bag.
        Google it.
        Just google it.
        Look it up.
        Look up at the sky.
        Look for the remote.
        Look out!
        Look at this.
        Find the keys.
        Find out who called.
        Find a way.
        Find me a pen.
        Find it yourself.
        Copy that, over.
        Copy that, thanks.
        Copy me on that email.
        Copy what I do.
        Back in a minute.
        Back in five.
        Be right back.
        Back to work.
        Back to you.
        Back to square one.
        Back up a little.
        Back to the drawing board.
        Delete that from your mind.
        Delete that from your memory.
        Delete my number.
        Remove your shoes.
        Remove the lid.
        Erase the board.
        Clear the table.
        Clear your head.
        Clear the room.
        Clear it with legal first.
        Wipe the counter.
        Wipe your feet.
        Stop the car.
        Stop it right now.
        Stop doing that.
        Stop by my office later.
        Stop listening to him.
        Stop writing and put your pens down.
        Keep going straight.
        Keep it down.
        Keep the change.
        Keep me posted.
        Continue without me.
        Select a card.
        Select the best candidate.
        Pick a card.
        Pick up the phone.
        Pick up the kids at four.
        Pick a number.
        Pick me up at eight.
        Choose a seat.
        Choose your words carefully.
        Press on regardless.
        Press the button.
        Press charges.
        Press down hard.
        Push the door.
        Push the button.
        Push it to next week.
        Push back the deadline.
        Hit the road.
        Hit the brakes.
        Hit the lights.
        Hit me up later.
        Hit send when you're ready.
        Tap the brakes.
        Tap him on the shoulder.
        Touch base next week.
        Touch your toes.
        Check the calendar.
        Check your email.
        Check the door.
        Check this out.
        Check with her first.
        Click with her.
        Check it twice.
        Check please.
        Enter the building.
        Enter the room.
        Enter at your own risk.
        Enter through the side door.
        Enter your name on the form.
        Scroll down the list of names.
        Save the date.
        Save it for later.
        Save me a seat.
        Save your breath.
        Save some for me.
        Save the receipt.
        Save your money.
        Undo the damage.
        Undo the top button.
        Undo your seatbelt.
        Scratch that itch.
        Scratch his back.
        Strike that from the record.
        Strike a pose.
        Switch to decaf.
        Switch to the other lane.
        Switch it off.
        Switch seats with me.
        Switch off the lights.
        Switch over to channel four.
        Move over.
        Move it to Tuesday.
        Move your car.
        Move to the left a bit.
        Move that to the top of the list.
        Move on to the next item.
        Move the meeting to the other room.
        Put it on the left.
        Put it on my tab.
        Put it on the top shelf.
        Put that back.
        Put it back where you found it.
        Put the kettle on.
        Send it to me by Friday.
        Send them the invoice.
        Send her my love.
        Send my regards.
        Send for the doctor.
        Send him in.
        Send it back to the kitchen.
        Submit to it.
        Submit your timesheet by noon.
        Show me the money.
        Show me how.
        Show me what you've got.
        Show me your hands.
        Show him the door.
        Show them around.
        Hide the presents.
        Hide your phone.
        Hide behind the couch.
        Bring up the kids right.
        Bring it up at the meeting.
        Bring your laptop.
        Bring me the file.
        Bring that back tomorrow.
        Pull up a chair.
        Pull up your socks.
        Pull over here.
        Pull the door shut.
        Start the car.
        Start the meeting without me.
        Start with the easy ones.
        Start from the top.
        Start up the grill.
        Run the numbers again.
        Run to the store.
        Run it by me first.
        Load the dishwasher.
        Load up the truck.
        Fire up the grill.
        Launch the product in May.
        Get the door.
        Get out of here!
        Get rid of it.
        Get rid of that old couch.
        Get me a coffee.
        Get me to the airport by six.
        Get back to me on that.
        Get out of the car.
        Get to the point.
        Get to work.
        Visit your grandmother.
        Head to the office.
        Head over to gate five.
        Jump to conclusions.
        Focus on your work.
        Focus on the road.
        Navigate to the nearest gas station.
        Turn it off.
        Turn it down.
        Turn left here.
        Turn the page.
        Turn on the lights.
        Turn off the TV.
        Turn it into a win.
        Make it quick.
        Make it a double.
        Make it stop.
        Make it work.
        Make it two.
        Make that three coffees.
        Make this a priority.
        Make it happen.
        Fix it yourself.
        Fix the sink.
        Fix that before the client sees it.
        Change it to Thursday.
        Change the batteries.
        Change your mind.
        Change lanes.
        Change that to a large.
        Replace the batteries.
        Replace him with someone better.
        Translate that for me.
        Rewrite the rules.
        Add it to the list.
        Add milk to the list.
        Add a little salt.
        Create a diversion.
        Cancel the meeting.
        Cancel my three o'clock.
        Cancel that order.
        Cancel that.
        Zoom in on the details.
        Refresh my memory.
        Refresh your drink?
        Reload the stapler.
        Cut it out.
        Cut that out.
        Cut the cake.
        Cut to the chase.
        Cut it in half.
        Paste it on the wall.
        Kill the lights.
        Kill the engine.
        Quit it.
        Quit complaining.
        Quit your job.
        Exit stage left.
        Exit through the gift shop.
        Leave it open.
        Leave the window open.
        Let it go.
        Let me think.
        Let me see.
        Let me see your phone.
        Let me write that down.
        Let me know.
        Let's go to lunch.
        Let's go back to the hotel.
        Let's go back to the budget.
        Let's move on.
        Let's close the deal.
        Let's open a bottle.
        Let's start over.
        Let's take a break.
        Let's switch seats.
        Let's see what's next.
        Let's call it a day.
        Wake up, sleepyhead.
        Wake me up at seven.
        Wake up and smell the coffee.
        Sleep on it.
        Sleep in tomorrow.
        Stand by for an update.
        Come back here.
        Come back tomorrow.
        Come back to me on that.
        Listen to me.
        Write to me.
        Write it on the board.
        Write this in your calendar.
        Write down the number.
        Jot down the address.
        Dictate the terms.
        Type it up and send it over.
        Type in your password.
        # Noun phrases and fragments
        New line of products.
        New paragraph in the contract.
        New window treatments.
        New tab on my bill.
        New chat with the team later.
        Next Tuesday at ten.
        Next up is marketing.
        Next line of defense.
        Next to the window.
        Next door neighbor.
        Next in line.
        Next one's on me.
        Another window in the kitchen.
        Another one bites the dust.
        Another round?
        Another day, another dollar.
        The other window is stuck.
        Other side of the street.
        More or less.
        More coffee, anyone?
        One more thing.
        One more time from the top.
        No more questions.
        No more coffee for me.
        No new messages.
        No line at the bank today.
        Type of thing.
        That type of thing.
        Type A personality.
        Type two diabetes.
        Zoom call at three.
        Zoom meeting in five minutes.
        Number seven on the list.
        Number two pencil.
        Number one priority.
        Number five is alive.
        Page three of the report.
        Tab's on me tonight.
        The tab is on me tonight.
        The select committee meets on Thursday.
        Press release goes out Monday.
        Select few.
        Close to the edge.
        Close to home.
        Close but no cigar.
        Close of business today.
        Open until nine.
        Open from nine to five.
        Open to suggestions.
        Open and shut case.
        Back of the line.
        Back in the day.
        Back at it again.
        Back row, please.
        Top of the morning.
        Top of the list.
        Top of the hour.
        Bottom of the barrel.
        Bottom of the ninth.
        All the way down the hall.
        All the way up the hill.
        To the top of the mountain.
        To the end of the road.
        Up to you.
        Up and down all day.
        Down the street on the left.
        Down in the basement.
        Down by two points.
        Down with the flu.
        Up in the attic.
        Up for discussion.
        Left hand side.
        Right hand drive.
        Right on time.
        Right after lunch.
        Right screen, wrong movie.
        The second screen is broken.
        Full screen TVs are on sale.
        Full of surprises.
        Send off for the retirement party.
        Search party.
        Search and rescue.
        Save point.
        Cut and dried.
        Cut above the rest.
        Copy and paste job.
        Copy of the contract.
        Paste in the fridge.
        Delete key is broken.
        Enter key is stuck.
        Escape room on Saturday.
        Escape plan.
        Control group.
        Control tower.
        Shift change at six.
        Shift manager.
        Alt text.
        Space for two more.
        Windows are dirty.
        Windows needs to restart again.
        Private window seats cost extra.
        Desktop computers are cheaper.
        Show of hands.
        Show and tell.
        Hide and seek.
        Hands free kit for the car.
        Start of the quarter.
        Start to finish.
        Stop sign.
        Stop and go traffic.
        Sleep mode on the TV.
        Question mark on the timing.
        Big question mark there.
        Exclamation point included.
        Undo button for life.
        Scratch paper.
        Scratch and sniff.
        Strike one.
        Strike three.
        Clear skies tomorrow.
        Clear as mud.
        Clean slate for everyone.
        Fresh tab of butter.
        # Phone calls
        Hello, this is Sam from accounting.
        Hi, can you hear me?
        You're breaking up.
        Hold on a second.
        Let me put you on hold.
        I'll call you back.
        Call me back when you get this.
        Thanks for calling.
        Talk to you later.
        Bye for now.
        Who's calling please?
        Sorry, wrong number.
        Can I take a message?
        I'll send you the details by email.
        I'll transfer you now.
        Please hold.
        One moment please.
        Go ahead, I'm listening.
        Sorry, go on.
        Sorry, you go first.
        I'm back, sorry about that.
        Okay, I'm back.
        Are you still there?
        I can't hear you.
        Can you repeat that?
        Say that again?
        Could you spell that for me?
        That's S as in Sam.
        Press one for sales.
        Press two for support.
        Press the pound key.
        Enter your account number.
        Enter your pin.
        Please enter your date of birth.
        Hit zero for an operator.
        Stay on the line.
        The line is busy.
        The line went dead.
        I'll text you the address.
        Text me when you land.
        Leave a message after the beep.
        Send it to my work email.
        Okay, send it over.
        Okay, go ahead.
        Okay, sounds good.
        Okay, next question.
        Okay, bye.
        Okay then.
        Okay, back to you.
        Yes, please.
        Yes, send it.
        Yes, go ahead.
        No, thanks.
        No, don't send it.
        No, go back.
        No, the other one.
        No, not that one.
        Yeah, close enough.
        Yeah, go for it.
        Yeah, that works.
        Right, moving on.
        Right, next one.
        Sure, go ahead.
        Sure, open it up.
        So, what's next?
        Well, enter at your own risk.
        Um, okay.
        Uh, hold on.
        Oh, never mind.
        Oh, forget it.
        Oh, stop it.
        Actually, never mind.
        Actually, scratch that idea.
        Wait, go back a second.
        Wait, what?
        Wait for me.
        Sorry, start over.
        Please, go ahead.
        Please stop.
        Please close the door.
        Please send my regards to your wife.
        Just a second.
        Just leave it.
        Just go.
        Just send me the bill.
        # Meetings
        Let's circle back to that.
        We can go back to that later.
        We'll come back to that.
        Moving on to the next item.
        Any other business?
        Any questions?
        That's a good question.
        Let me share my screen.
        Can everyone see my screen?
        You're on mute.
        I think you're on mute.
        Can you go back one slide?
        Go back to the previous slide.
        Next slide, please.
        Can you scroll down a little for me?
        Scroll up, I missed that.
        Could you zoom in on that chart?
        I'll take notes.
        Can you take notes?
        Who's taking notes?
        Take notes, please.
        I'll write that down.
        Write that down.
        Let's park that for now.
        Let's take this offline.
        I'll follow up by email.
        I'll send the minutes after the meeting.
        We need to close the loop on that.
        We need to switch to plan B.
        Let's start with the numbers.
        Show me the numbers.
        The numbers look good.
        What do the numbers say?
        Run the numbers by finance.
        First item on the agenda.
        Last item on the agenda.
        Let's stop there.
        Let's stop here for today.
        Good place to stop.
        That's all from me.
        Over to you, Maria.
        Back to you, Tom.
        Thanks, everyone.
        See you next week.
        Same time next week.
        Meeting adjourned.
        I have a hard stop at three.
        I need to drop off in five minutes.
        I have to jump to another call.
        Can we move this to Thursday?
        Let's push it to next week.
        Put it in the calendar.
        Put a pin in it.
        Send me the deck.
        Send the invite to everyone.
        I'll open it up for questions.
        The floor is open.
        We're back.
        And we're back.
        Are we done?
        We're done here.
        I'm done.
        All done here.
        # Office and home
        Want a coffee?
        I'm going to grab lunch.
        Back from lunch.
        Out to lunch.
        The printer is jammed again.
        The wifi is down.
        My laptop is frozen.
        Did you try turning it off and on again?
        Restart it and see.
        Close the fridge door.
        Who left the window open?
        It's freezing, close the window.
        It's stuffy, open a window.
        Leave the door open.
        Keep the door closed.
        Lock the door when you leave.
        The door is stuck.
        Mind the gap.
        Watch your step.
        Coming through.
        Bless you.
        Excuse me.
        Pardon?
        Good morning.
        Good night.
        See you tomorrow.
        Have a good one.
        Happy birthday!
        Thank you so much.
        You're welcome.
        No problem.
        No worries.
        My pleasure.
        What time is it?
        What day is it today?
        What's for lunch?
        How was your weekend?
        How's it going?
        Long time no see.
        I'll be right there.
        I'm on my way.
        I'm running late.
        I'll be back in five.
        I'll be back.
        Dinner's ready.
        Time for bed.
        Lights out.
        The dog needs to go out.
        Did you feed the cat?
        Turn the heat up.
        Turn the music down.
        It's too loud in here.
        Pass the salt.
        Enough already.
        That's it for today.
        Call it a day.
        See you later.
        # Radio, TV and video
        And now, back to the studio.
        We'll be right back after this.
        Stay tuned.
        Don't touch that dial.
        Coming up next, the weather.
        Next on the list is the budget.
        Up next, sports.
        Breaking news tonight.
        Subscribe and hit the bell.
        Swipe up for more.
        Like and subscribe.
        Smash that like button.
        Press play.
        Hit pause.
        Roll the tape.
        Cut to commercial.
        And cut!
        Take two.
        Action!
        Welcome back, everyone.
        Thanks for watching.
        # Longer sentences
        I think we should go back to the first option and take another look at the numbers.
        When you get a minute, could you send me the file we talked about yesterday?
        She said she would close the account as soon as the check clears.
        If you open the window the papers are going to fly everywhere.
        The new line of products launches next week, so save the date.
        He told me to delete everything from the old server before Friday.
        We went back and forth on it for an hour and then just closed the deal.
        Scroll down the list of names and tell me if you see anyone you know.
        Go back to the store and ask them for a refund, they still have the receipt.
        Press on with the plan and we will see where we are at the end of the month.
        Type of thing you only see once in a lifetime, honestly.
        Search me, I have no idea where he put the keys this time.
        Copy that, over and out, we're heading back to base now.
        Next week I'm in Chicago, so let's switch our call to the week after.
        Stop it, both of you, or we are going straight back home.
        Open the door for him, his hands are full with all those boxes.
        Send it tomorrow morning, there's no rush on this one at all.
        Save the date, we're getting married on the twelfth of June.
        Enter the building through the side door because the front one is locked.
        Close enough for government work, as my old boss used to say.
        Switch to decaf after noon or you will never get to sleep tonight.
        Show me the money and then we can talk about signing the contract.
        Number seven on the list is the one I was telling you about.
        Select committee members were told to keep the report confidential.
        Delete that from your mind, it never happened and we never spoke of it.
        Undo the damage first, then we can talk about what comes next.
        Click with her and you'll get along fine with the whole family.
        Maximize profits and minimize risk, that's the whole strategy in one line.
        Refresh my memory, when exactly did we agree to that deadline?
        Zoom call at three with the client and then I'm free for the rest of the day.
        # Held out: written after the rules, to see whether they hold for talk they were not made from
        Open the gate for Maria.
        Open up, it's the police.
        Open Saturdays only.
        Open Table has a reservation for us.
        Open Monday.
        Close Sunday.
        Close the Henderson account.
        Close the Henderson deal by Friday.
        Close out the Miller file.
        Close the file on that one.
        Close the folder and hand it to me.
        Close the door, Sam.
        Close it, Tom.
        Close that, would you?
        Shut the laptop.
        Shut the browser down before you leave.
        Quit Chrome and see if that helps.
        Quit smoking.
        Quit Facebook years ago.
        Exit Chrome first.
        Exit the highway at Springfield.
        Kill the app and restart it.
        Go to Sam's office.
        Go to Chicago next week.
        Go to Mom's for dinner.
        Go to Starbucks and get me a latte.
        Go to Google and type in your name.
        Go to the Smith wedding.
        Go to Mr. Lee's class.
        Go to Page for the answers.
        Go to Settings and turn on Bluetooth.
        Go to the settings and check the wifi.
        Go to the website and fill out the form.
        Go to the page I sent you.
        Go to the last page of the contract.
        Go to the link I sent.
        Go to the file cabinet.
        Go to the window and wave.
        Go to the top floor.
        Go to the bottom of the hill.
        Go to the top of the stairs.
        Go back to the Henderson thing for a second.
        Go back a bit.
        Go forward with the plan.
        Switch to Teams, the audio is better.
        Switch to Sam's team.
        Launch Friday at noon.
        Launch the Apollo campaign.
        Start Chrome up again and see.
        Start Monday.
        Start Windows in safe mode.
        Start the Zoom.
        Bring up Excel in the meeting tomorrow.
        Bring up the Henderson thing.
        Bring up Monday's numbers.
        Pull up Google Maps on your phone.
        Pull up the Miller contract.
        Pull up the file.
        Take me to Chicago.
        Visit Paris in the spring.
        Visit Grandma on Sunday.
        Navigate to Main Street.
        Head to Costco.
        Jump to Tuesday.
        Focus on Henderson first.
        Click on the link she sent.
        Click it and see what happens.
        Click through the slides quickly.
        Click your heels three times.
        Double click the icon on your desktop.
        Right click and choose Save As.
        Press Play on the remote.
        Press F to pay respects.
        Press any key to continue.
        Press star to repeat this message.
        Press nine to hear more options.
        Hit Enter after you type it.
        Hit Reply All by mistake.
        Hit Sam up about it.
        Tap Settings on your phone.
        Tap the screen twice.
        Push Tuesday to Wednesday.
        Select Continue on the next screen.
        Select All and then hit Delete.
        Select all that apply.
        Pick Tuesday.
        Pick Sam for the team.
        Scroll down to the bottom of the form.
        Scroll down a bit and you'll see it.
        Scroll through the photos.
        Scroll back to where we were.
        Keep scrolling until you see the blue button.
        Zoom out so we can see the whole thing.
        Zoom Henderson at two.
        Page down a couple of times.
        Page Dr. Miller.
        Type in the address.
        Type it in the box.
        Type your email address here.
        Type faster.
        Type B is more common.
        Typed it up already.
        Write Sam a note.
        Search for it on Amazon.
        Search Google for it.
        Google the address.
        Google Maps says ten minutes.
        Google Henderson's company.
        Look up the number for me.
        Look up Henderson in the directory.
        Look up, there's a plane.
        Find Sam on LinkedIn.
        Find the Henderson file.
        Find it on the page.
        Copy the file to a USB stick.
        Copy the link and send it to me.
        Copy Sam on that.
        Cut the last paragraph, it's too long.
        Delete the last sentence, it doesn't add anything.
        Delete the file when you're done.
        Delete the email from Henderson.
        Delete Sam's number.
        Remove Sam from the list.
        Replace the filter every three months.
        Change Monday to Tuesday.
        Change the meeting to Thursday.
        Swap Monday with Friday.
        Redo the whole thing.
        Redo that.
        Save the file as a PDF.
        Save the document before you close it.
        Save as.
        Paste the link in the chat.
        Paste it into the email.
        Refresh the page and try again.
        Reload it.
        New tab, same problem.
        New window, new me.
        New Chrome update again.
        Next tab over is the summary.
        Next window on the left is his office.
        Previous page had the total.
        Last tab on the right.
        Reopen the ticket.
        Minimize the window and look behind it.
        Maximize the window so I can see.
        Maximize your time.
        Full screen it.
        Show desktop icons.
        Show numbers for last quarter.
        Show the numbers to finance.
        Show links to the sources.
        Show buttons on the left.
        Show grid lines in the chart.
        Show windows of opportunity.
        Hide the numbers from the client.
        Stop listening and start talking.
        Stop typing for a second and look at me.
        Start typing whenever you're ready.
        Start dictating the letter.
        Go to sleep, kids.
        Wake up, Sam.
        Wake up Dilo fans.
        Sleep mode drains the battery.
        Hands free calling is illegal there.
        Turn off hands free and pick up.
        Press enter to continue.
        Press enter when you're done.
        Press Enter, then Tab.
        Next field is your phone number.
        Send the Henderson email.
        Send it to Henderson.
        Submit the form.
        Post it.
        Put the TV on the other screen.
        Snap out of it.
        Alt tab to the other one.
        Switch windows with him.
        Take a screenshot.
        Mute Sam.
        Unmute yourself, Sam.
        Dilo sounds like a nice app.
        Dilo, though, is different.
        Hey, Dilo is listening.
        Okay Google, set a timer.
        Hey Siri, call Mom.
        Alexa, stop.
        Open with a joke.
        Open on a high note.
        Open the floor for questions.
        Open the kimono a little.
        Open a ticket with IT.
        Open a tab at the bar.
        Open an account with Chase.
        Open Outlook and you'll see the invite.
        Open Slack when you get a chance.
        Open Excel, I'll wait.
        Open PowerPoint to slide six.
        Open Word is free now, apparently.
        Open Zoom five minutes early.
        Open House is on Sunday.
        Open Door Policy, they call it.
        Close Monday's books.
        Close Outlook before you update.
        Close Excel, it's hogging memory.
        Close Teams and rejoin.
        Close this one out.
        Close that ticket.
        Close this ticket for me.
        Close that tab, you have too many open.
        Close this deal and we're golden.
        Close the current quarter strong.
        Close the active accounts.
        Close that window, there's a draft.
        Close this window of opportunity.
        Go to Chrome settings and clear the cache.
        Go to Gmail and check.
        Go to Amazon and order more.
        Go to Netflix, there's a new season.
        Go to YouTube and search for it.
        Go to LinkedIn and look him up.
        Go to Slack for that.
        Go to Excel for the numbers.
        Go to Sales for approval.
        Go to Legal with that.
        Go to Finance first.
        Go to Marketing and ask.
        Go to Mexico for the holidays.
        Go to Room Three.
        Go to Gate Twelve.
        Go to Building B.
        Go to Section Four of the contract.
        Go to Page Six.
        Go to Slide Ten.
        Go to Step Two.
        Go to Plan B.
        Go to DEFCON one.
        Go to IKEA on a Saturday, I dare you.
        Go to Dr. Patel.
        Go to Maria with it.
        Go to Henderson directly.
        Go back to Excel if that's easier.
        Go back to Slide Three.
        Go back to Step One.
        Switch to Plan B.
        Switch to Spanish for a moment.
        Switch to Zoom, Teams is broken.
        Switch to Camera Two.
        Switch to John's screen.
        Open Friday's file.
        Open Sarah's email.
        Open PDF only.
        Launch Excel on Monday.
        Launch Phase Two.
        Start Phase Two.
        Start Excel training next week.
        Start Outlook off right.
        Start Zoom late.
        Start Word of the Day.
        Bring up Slack in the meeting.
        Pull up Henderson's file.
        Click Submit when you're done.
        Click here to unsubscribe.
        Click on the link in your email.
        Click on File, then Save As.
        Click the button.
        Press One for English.
        Press Two for Spanish.
        Press Zero to speak to an agent.
        Press OK.
        Press Send.
        Press Pause.
        Press Record.
        Press Mute.
        Press Delete.
        Hit Send.
        Hit Reply.
        Hit Record.
        Hit Pause for a second.
        Hit Delete.
        Hit Save.
        Hit Mute.
        Select File.
        Select Print.
        Select English.
        Select Yes.
        Select the text.
        Choose File.
        Choose Yes.
        Pick Maria.
        Tap Next.
        Tap Done.
        Push Send.
        Save As a PDF.
        Print Screen.
        Print the page.
        Print it.
        Copy John.
        Paste Special.
        New Folder.
        New Message.
        New York.
        New Jersey next week.
        Next Tuesday.
        Last Page.
        Previous Owner.
        Refresh Rate is sixty.
        Reload Chrome.
        Restart Chrome.
        Restart the computer.
        Shut down the computer.
        Log out.
        Sign out.
        Lock the screen.
        Lock the door.
        Turn off the monitor.
        Turn off the lights.
        Turn it off and on again.
        Turn up the volume.
        Volume up.
        Unmute.
        Play.
        Pause.
        Pause the video.
        Play the video.
        Skip.
        Skip ahead.
        Skip this one.
        Answer the phone.
        Hang up.
        Call John.
        Email John.
        Text Maria.
        Message Sam on Slack.
        Reply All.
        Forward it to John.
        Screenshot that.
        Zoom in on that.
        Scroll.
        Scroll for me.
        Scroll Lock is on.
        Scroll past the ads.
        Down a bit.
        Up a little.
        A little more.
        Stop scrolling.
        Dilo's great.
        Dilo. Stop.
        Choose Option B.
        Choose Save As.
        """;

    public static readonly string[] Corpus = Said.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToArray();

    /// <summary>As written, without the mark at the end, with a full stop instead, and in small letters (no name keeps its capital).</summary>
    private static IEnumerable<string> Ways(string said)
    {
        var bare = said.TrimEnd('.', '?', '!');
        return new[] { said, bare, bare + ".", said.ToLowerInvariant(), bare.ToLowerInvariant() }.Distinct();
    }

    private static string Key(string said) => said.ToLowerInvariant().TrimEnd('.', '?', '!');

    // "Scroll:down", "Window:close|of=chrome", "Keys:new tab", or the kind for what isn't a navigation.
    private static string Show(VoiceCommand command)
    {
        if (command.Kind != CommandKind.Navigate || command.Go is not { } go) return command.Kind.ToString();
        return go.Kind + ":" + (go.Kind == NavKind.Number ? go.Amount.ToString() : go.Target) + (go.Of is { Length: > 0 } of ? "|of=" + of : "") + (go.New is { Length: > 0 } fresh ? "|new=" + fresh : "")
            + (go.ThenType is { Length: > 0 } typed ? "|type=" + typed : "") + (go.ThenEnter ? "|enter" : "");
    }

    private static VoiceCommand Cold(string said, IReadOnlyCollection<string>? ownWords = null, VoiceCommand? again = null) =>
        Commands.Parse(said, ownWords, handsFree: true, again: again, openMic: true);

    /// <summary>The command key's reading: the steps, each as a command for sure.</summary>
    private static string WithTheCommandKey(string said) => string.Join(" + ", CommandSteps.Split(said).Select(s => Show(Commands.Parse(s, handsFree: true))));

    // Said to a person, and word for word a command that loses nothing: the page moves, or Dilo (already awake) wakes.
    private static readonly Dictionary<string, string> Harmless = new()
    {
        ["go up"] = "Scroll:up",
        ["go down"] = "Scroll:down",
        ["can you scroll down a little for me"] = "Scroll:down",
        ["wake up"] = "Wake:",
    };

    // What the dictation key acts on when it's the whole dictation. These are its commands, said on their own: the keys
    // ("Enter.", "Tab.", "Send it."), taking back the last dictation ("Delete that."), "Start over.", and an instruction
    // for the AI about what was just written ("Make it …", "Change it to …"), which the AI itself may still judge to be
    // words. "Answer", "Hunter", "Center" and "Presenter" are what the engine makes of a lone "Enter", and "Next slide" of
    // "Next line". "Replace him with …" only changes anything if "him" stands in the text.
    private static readonly Dictionary<string, string> SaidAloneToTheDictationKey = new()
    {
        ["enter"] = "Enter", ["send"] = "Enter", ["send it"] = "Enter", ["send that"] = "Enter",
        ["answer"] = "Enter", ["hunter"] = "Enter", ["center"] = "Enter", ["presenter"] = "Enter",
        ["tab"] = "Tab", ["undo"] = "Undo",
        ["delete"] = "ScratchThat", ["delete that"] = "ScratchThat", ["delete it"] = "ScratchThat", ["erase that"] = "ScratchThat", ["remove it"] = "ScratchThat", ["cancel that"] = "ScratchThat",
        ["start over"] = "ClearAll",
        ["turn it into a win"] = "Rewrite", ["make it quick"] = "Rewrite", ["make it a double"] = "Rewrite", ["make it stop"] = "Rewrite", ["make it work"] = "Rewrite",
        ["make it two"] = "Rewrite", ["make that three coffees"] = "Rewrite", ["make this a priority"] = "Rewrite", ["make it happen"] = "Rewrite",
        ["change it to thursday"] = "Rewrite", ["change that to a large"] = "Rewrite", ["translate that for me"] = "Rewrite", ["put it in the calendar"] = "Rewrite",
        ["next slide"] = "LineBreak", ["next slide, please"] = "LineBreak",
    };

    [Fact]
    public void The_list_is_long_and_mixed()
    {
        Assert.True(Corpus.Length >= 600, $"{Corpus.Length} things said");
        Assert.Equal(Corpus.Length, Corpus.Select(Key).Distinct().Count());
        int Words(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        Assert.True(Corpus.Count(s => Words(s) == 1) >= 100);
        Assert.True(Corpus.Count(s => Words(s) == 2) >= 200);
        Assert.True(Corpus.Count(s => Words(s) >= 8) >= 40);
        Assert.Contains(Corpus, s => s.EndsWith('?'));
        Assert.Contains(Corpus, s => !".?!".Contains(s[^1]));
        foreach (var known in new[] { "she closed the window", "open the door for him", "go to the store later", "i'll send it tomorrow", "search me", "copy that, over", "back in a minute",
            "delete that from your mind", "new line of products", "next week", "stop it", "more coffee", "select committee", "type of thing", "press on", "enter the building", "tab's on me",
            "scroll down the list of names", "close the deal", "save the date", "undo the damage", "scratch that itch", "switch to decaf", "zoom call at three", "maximize profits", "minimize risk",
            "refresh my memory", "go back to bed", "click with her", "show me the money", "number seven on the list", "seven", "okay", "yes", "no", "what", "right", "left at the lights",
            "another window", "close enough" })
            Assert.Contains(known, Corpus.Select(Key));
    }

    [Fact]
    public void An_open_microphone_takes_none_of_it_for_a_command()
    {
        var fired = new List<string>();
        foreach (var said in Corpus)
            foreach (var way in Ways(said))
            {
                var expected = Harmless.GetValueOrDefault(Key(said), "None");
                var got = Show(Cold(way));
                if (got != expected) fired.Add($"“{way}” → {got}");
                // In several steps ("…, then …") it's no order either.
                var steps = CommandSteps.Split(way, openMic: true);
                if (steps.Count != (expected == "None" ? 0 : 1)) fired.Add($"“{way}” → steps: {string.Join(" | ", steps)}");
            }
        Assert.True(fired.Count == 0, $"{fired.Count} taken for a command:\n" + string.Join("\n", fired));
    }

    [Fact]
    public void Nor_with_the_persons_own_words_known_or_a_click_just_done()
    {
        string[] own = ["Claude", "QoreBit", "Dilo app", "Henderson"];
        var clicked = Commands.Parse("Click Send", handsFree: true);
        var pressed = Commands.Parse("Press control W", handsFree: true);
        Assert.Equal(NavKind.Click, clicked.Go!.Kind);
        Assert.Equal(NavKind.Keys, pressed.Go!.Kind);
        var fired = new List<string>();
        foreach (var said in Corpus)
        {
            var expected = Harmless.GetValueOrDefault(Key(said), "None");
            // "More", "again", "another one", "go on" from the room don't click or press a key once more.
            foreach (var again in new[] { null, clicked, pressed })
                if (Show(Cold(said, own, again)) is var got && got != expected) fired.Add($"“{said}” → {got}");
        }
        Assert.True(fired.Count == 0, $"{fired.Count} taken for a command:\n" + string.Join("\n", fired));
    }

    [Fact]
    public void After_a_scroll_the_room_can_at_most_move_the_page()
    {
        var scrolled = Commands.Parse("Scroll down", handsFree: true);
        foreach (var said in Corpus)
            Assert.True(Cold(said, again: scrolled) is { Kind: CommandKind.None } or { Go.Kind: NavKind.Scroll or NavKind.Wake }, said);
        // A scroll that's going by itself is stopped in a word, whoever says it.
        var gliding = Commands.Parse("Keep scrolling down", handsFree: true);
        Assert.Equal("Scroll:stop", Show(Cold("Stop.", again: gliding)));
    }

    [Fact]
    public void The_dictation_key_types_it()
    {
        var acted = new List<string>();
        foreach (var said in Corpus)
        {
            var expected = SaidAloneToTheDictationKey.GetValueOrDefault(Key(said), "");
            foreach (var way in Ways(said))
            {
                // Getting around the PC is for the command key: the dictation key types "go to the store" (the app
                // drops every navigation it's given here). What counts is what edits the text.
                // "Delete the email from Henderson" only deletes when those words are in the box: with other text there it's
                // typed (or, for a few words after "delete", the pill asks), and with no text there it's always typed.
                var got = Dictated.Outcome(way);
                if (got == "Offer") got = Dictated.Outcome(way, "");
                if (got.Length == 0 && Commands.LineBreaks(way) != way.Trim(' ')) got = "LineBreak";
                if (got != expected) acted.Add($"“{way}” → {(got.Length == 0 ? "typed" : got)}, expected {(expected.Length == 0 ? "typed" : expected)}");
                // No Enter pressed after the words either ("… press enter" at the end of a dictation does that).
                if (expected != "Enter" && Commands.BeforeEnter(way) is not null) acted.Add($"“{way}” → Enter after the words");
            }
        }
        Assert.True(acted.Count == 0, $"{acted.Count} not as expected:\n" + string.Join("\n", acted));
        // Nothing in the list of exceptions that isn't in the corpus.
        Assert.All(SaidAloneToTheDictationKey.Keys, k => Assert.Contains(k, Corpus.Select(Key)));
        Assert.All(Harmless.Keys, k => Assert.Contains(k, Corpus.Select(Key)));
    }

    // What still works cold: an order in plain words, from the first word, about something named like a thing on a computer.
    [Theory]
    [InlineData("Scroll down.", "Scroll:down")]
    [InlineData("Scroll up a little.", "Scroll:up")]
    [InlineData("scroll down", "Scroll:down")]
    [InlineData("Scroll down a bit please", "Scroll:down")]
    [InlineData("Can you scroll down?", "Scroll:down")]
    [InlineData("Could you please scroll up?", "Scroll:up")]
    [InlineData("Okay, scroll down.", "Scroll:down")]
    [InlineData("Please scroll down.", "Scroll:down")]
    [InlineData("Keep scrolling.", "Scroll:down")]
    [InlineData("Keep scrolling down slowly.", "Scroll:down")]
    [InlineData("Go to the top.", "Scroll:top")]
    [InlineData("Scroll to the bottom.", "Scroll:bottom")]
    [InlineData("Scroll all the way down.", "Scroll:bottom")]
    [InlineData("Page down.", "Keys:page down")]
    [InlineData("Zoom in.", "Keys:zoom in")]
    [InlineData("Zoom out a bit.", "Keys:zoom out")]
    [InlineData("Reset zoom.", "Keys:reset zoom")]
    [InlineData("Show numbers.", "ShowNumbers:")]
    [InlineData("Go to Target.", "Go:target")]
    [InlineData("Go back to Chicago.", "Go:chicago")]
    [InlineData("Switch to Verizon.", "Go:verizon")]
    [InlineData("Click Next.", "Click:next")]
    [InlineData("Click OK.", "Click:ok")]
    [InlineData("Click the red button.", "Click:red button")]
    [InlineData("Press the red button.", "Click:red button")]
    [InlineData("Hit the Like button.", "Click:like button")]
    [InlineData("Type the code they sent you.", "Type:The code they sent you.")]
    [InlineData("Search for flights to Denver.", "Search:flights to Denver")]
    [InlineData("Save the file.", "Keys:save")]
    [InlineData("Refresh the page.", "Keys:refresh")]
    [InlineData("Start typing.", "StartTyping:")]
    [InlineData("Press escape.", "Keys:escape")]
    [InlineData("Tab over to the next field.", "Tab")]
    [InlineData("Move it to the other monitor.", "Window:monitor other")]
    [InlineData("Copy the selection.", "Keys:copied")]
    [InlineData("Minimize this.", "Window:minimize")]
    [InlineData("Show the numbers.", "ShowNumbers:")]
    [InlineData("Show links.", "ShowNumbers:link")]
    [InlineData("Show buttons.", "ShowNumbers:button")]
    [InlineData("Hide numbers.", "Hide:")]
    [InlineData("Show grid.", "ShowGrid:")]
    [InlineData("Click Send.", "Click:send")]
    [InlineData("Click send.", "Click:send")]
    [InlineData("Click on the Send button.", "Click:send button")]
    [InlineData("Click the first link.", "Click:first link")]
    [InlineData("Double click Budget.", "DoubleClick:budget")]
    [InlineData("Right click the file.", "RightClick:file")]
    [InlineData("Press the Send button.", "Click:send button")]
    [InlineData("Go to Chrome.", "Go:chrome")]
    [InlineData("Go to Claude.", "Go:claude")]
    [InlineData("Switch to Slack.", "Go:slack")]
    [InlineData("Open Chrome.", "Go:chrome")]
    [InlineData("Open Calculator.", "Go:calculator")]
    [InlineData("Launch Notepad.", "Go:notepad")]
    [InlineData("Start Chrome.", "Go:chrome")]
    [InlineData("Bring up Excel.", "Go:excel")]
    [InlineData("Open the Chrome app.", "Go:chrome app")]
    [InlineData("Open the downloads folder.", "Go:downloads folder")]
    [InlineData("Go to the settings page.", "Go:settings page")]
    [InlineData("Go to the pricing page.", "Go:pricing page")]
    [InlineData("Open my inbox.", "Go:inbox")]
    [InlineData("Go to the QoreBit chat.", "Chat:qorebit")]
    [InlineData("Go to the Dilo app chat.", "Chat:dilo app")]
    [InlineData("Go to the general channel.", "Chat:general")]
    [InlineData("Go to the Dilo app chat and type hello.", "Chat:dilo app|type=Hello.")]
    [InlineData("Go to Claude and type I'll be there at five.", "Go:claude|type=I'll be there at five.")]
    [InlineData("Open a new Chrome window.", "Go:chrome|new=window")]
    [InlineData("Open Chrome in a new window.", "Go:chrome|new=window")]
    [InlineData("Go to youtube.com.", "Site:youtube.com")]
    [InlineData("Go to YouTube dot com.", "Site:youtube.com")]
    [InlineData("Search for cheap flights to Denver.", "Search:cheap flights to Denver")]
    [InlineData("Search Google for restaurants near me.", "Search:restaurants near me")]
    [InlineData("Find invoice on this page.", "Find:invoice")]
    [InlineData("New tab.", "Keys:new tab")]
    [InlineData("Open a new tab.", "Keys:new tab")]
    [InlineData("Next tab.", "Keys:next tab")]
    [InlineData("Previous tab.", "Keys:previous tab")]
    [InlineData("Reopen the closed tab.", "Keys:reopen tab")]
    [InlineData("Close this tab.", "Keys:close tab")]
    [InlineData("Close the current tab.", "Keys:close tab")]
    [InlineData("Close this window.", "Window:close")]
    [InlineData("Close that window.", "Window:close")]
    [InlineData("Close the Chrome window.", "Window:close|of=chrome")]
    [InlineData("Minimize this window.", "Window:minimize")]
    [InlineData("Minimize the Word window.", "Window:minimize|of=word")]
    [InlineData("Maximize.", "Window:maximize")]
    [InlineData("Maximize it.", "Window:maximize")]
    [InlineData("Maximize this window.", "Window:maximize")]
    [InlineData("Go full screen.", "Window:maximize")]
    [InlineData("Exit full screen.", "Window:restore")]
    [InlineData("Next window.", "Window:next")]
    [InlineData("Switch windows.", "Window:next")]
    [InlineData("Show desktop.", "Keys:desktop")]
    [InlineData("Open alt tab.", "Window:switcher")]
    [InlineData("Show windows.", "Window:switcher")]
    [InlineData("Move it to the other monitor.", "Window:monitor other")]
    [InlineData("Move this to the second screen.", "Window:monitor 2")]
    [InlineData("Move Chrome to the other monitor.", "Window:monitor other|of=chrome")]
    [InlineData("Snap it to the left.", "Keys:left")]
    [InlineData("Go back.", "Keys:back")]
    [InlineData("Go back a page.", "Keys:back")]
    [InlineData("Go forward.", "Keys:forward")]
    [InlineData("Refresh the page.", "Keys:refresh")]
    [InlineData("Reload this page.", "Keys:refresh")]
    [InlineData("Press enter.", "Enter")]
    [InlineData("Hit enter.", "Enter")]
    [InlineData("Press the enter key.", "Enter")]
    [InlineData("Press return.", "Enter")]
    [InlineData("Press escape.", "Keys:escape")]
    [InlineData("Press tab.", "Tab")]
    [InlineData("Press down five times.", "Keys:down")]
    [InlineData("Press control S.", "Keys:control s")]
    [InlineData("Press control shift T.", "Keys:control shift t")]
    [InlineData("Select all.", "Keys:select all")]
    [InlineData("Copy the selection.", "Keys:copied")]
    [InlineData("Save the file.", "Keys:save")]
    [InlineData("Save this document.", "Keys:save")]
    [InlineData("Type hello world.", "Type:Hello world.")]
    [InlineData("Type, hello world.", "Type:Hello world.")]
    [InlineData("Type hello world and press enter.", "Type:Hello world|enter")]
    [InlineData("Type of course I will.", "Type:Of course I will.")]
    [InlineData("Start typing.", "StartTyping:")]
    [InlineData("Start dictating.", "StartTyping:")]
    [InlineData("Typing mode.", "StartTyping:")]
    [InlineData("Stop typing.", "StopTyping:")]
    [InlineData("Go to sleep.", "Sleep:")]
    [InlineData("Sleep mode.", "Sleep:")]
    [InlineData("Wake up.", "Wake:")]
    [InlineData("Wake up Dilo.", "Wake:")]
    [InlineData("Dilo.", "Wake:")]
    [InlineData("Stop listening.", "HandsFreeOff:")]
    [InlineData("Turn off hands free.", "HandsFreeOff:")]
    [InlineData("Hands free off.", "HandsFreeOff:")]
    [InlineData("Open my email.", "Go:email")]
    [InlineData("Open Notepad and type hello world.", "Go:notepad|type=Hello world.")]
    public void A_plain_order_still_counts_with_nothing_said_before(string said, string what) => Assert.Equal(what, Show(Cold(said, ["QoreBit"])));

    // "Dilo, …": it's for Dilo however it's put, as with the command key.
    [Theory]
    [InlineData("Dilo, another window.", "Keys:new window")]
    [InlineData("Hey Dilo, close it.", "Window:close")]
    [InlineData("Dilo, copy that.", "Keys:copied")]
    [InlineData("Okay Dilo, send it.", "Enter")]
    [InlineData("Dilo, switch to decaf.", "Go:decaf")]
    [InlineData("Dillow, back.", "Keys:back")]
    [InlineData("So, Dilo, open bar.", "Go:bar")]
    public void Said_to_Dilo_by_name_it_counts_however_its_put(string said, string what)
    {
        Assert.True(Commands.SaidToDilo(said));
        Assert.Equal(what, Show(Cold(said)));
    }

    [Theory]
    [InlineData("Dilo is broken again.")]
    [InlineData("Dilo was great today.")]
    [InlineData("Dilo, how are you?")]
    [InlineData("Have you tried Dilo?")]
    [InlineData("I told Dilo to close it.")]
    public void Talk_about_Dilo_is_talk(string said) => Assert.Equal(CommandKind.None, Cold(said).Kind);

    // The looser words, and everyday talk that is word for word a loose command: not from the room, but still a command
    // with the command key (and in hands-free right after another command, where openMic is false).
    [Theory]
    [InlineData("Another window.", "Keys:new window")]
    [InlineData("Other window.", "Window:next")]
    [InlineData("Close enough.", "Window:close|of=enough")]
    [InlineData("Copy that.", "Keys:copied")]
    [InlineData("Copy.", "Keys:copied")]
    [InlineData("Save it.", "Keys:save")]
    [InlineData("Cut it.", "Keys:cut")]
    [InlineData("Paste it.", "Keys:pasted")]
    [InlineData("Paste it here.", "Keys:pasted")]
    [InlineData("Send it.", "Enter")]
    [InlineData("Send the message.", "Enter")]
    [InlineData("Enter.", "Enter")]
    [InlineData("Delete that.", "ScratchThat")]
    [InlineData("Scratch that.", "ScratchThat")]
    [InlineData("Delete the last three words.", "Delete")]
    [InlineData("Delete everything after Monday.", "Delete")]
    [InlineData("Delete the last sentence.", "Delete")]
    [InlineData("Undo the last change.", "Undo")]
    [InlineData("Undo that.", "Undo")]
    [InlineData("Delete the word banana.", "Delete")]
    [InlineData("Replace cloud with Claude.", "Delete")]
    [InlineData("Remove the last line.", "Delete")]
    [InlineData("Cut the last sentence.", "Delete")]
    [InlineData("Undo it.", "Undo")]
    [InlineData("Delete the last paragraph.", "Delete")]
    [InlineData("Erase the last word.", "Delete")]
    [InlineData("Replace the word big with large.", "Delete")]
    [InlineData("Change the word good to great.", "Delete")]
    [InlineData("Cancel that.", "ScratchThat")]
    [InlineData("Delete the last one.", "ScratchThat")]
    [InlineData("Close it.", "Window:close")]
    [InlineData("Close the window.", "Window:close")]
    [InlineData("Shut the window.", "Window:close")]
    [InlineData("Close the tab.", "Keys:close tab")]
    [InlineData("Close Chrome.", "Window:close|of=chrome")]
    [InlineData("Close the deal.", "Window:close|of=deal")]
    [InlineData("Hide it.", "Window:minimize")]
    [InlineData("Back.", "Keys:back")]
    [InlineData("Forward.", "Keys:forward")]
    [InlineData("Refresh.", "Keys:refresh")]
    [InlineData("Undo.", "Undo")]
    [InlineData("Click.", "Click:")]
    [InlineData("Click here.", "Click:")]
    [InlineData("Double click.", "DoubleClick:")]
    [InlineData("Sleep.", "Sleep:")]
    [InlineData("Take a nap.", "Sleep:")]
    [InlineData("Stand by.", "Sleep:")]
    [InlineData("Mute yourself.", "Sleep:")]
    [InlineData("I'm back.", "Wake:")]
    [InlineData("Are you there?", "Wake:")]
    [InlineData("Take notes.", "StartTyping:")]
    [InlineData("Dictate.", "StartTyping:")]
    [InlineData("Numbers.", "ShowNumbers:")]
    [InlineData("The grid.", "ShowGrid:")]
    [InlineData("Second monitor.", "Window:monitor 2")]
    [InlineData("Incognito.", "Keys:private window")]
    [InlineData("Full screen.", "Window:maximize")]
    [InlineData("Control C.", "Keys:control c")]
    [InlineData("Down arrow.", "Keys:down arrow")]
    [InlineData("To the top.", "Scroll:top")]
    [InlineData("Take that back.", "Undo")]
    [InlineData("Put that back.", "Undo")]
    [InlineData("Start over.", "ClearAll")]
    [InlineData("Start again.", "ClearAll")]
    [InlineData("Open bar.", "Go:bar")]
    [InlineData("Open the door.", "Go:door")]
    [InlineData("Open the door for him.", "Go:door for him")]
    [InlineData("Go to the store later.", "Go:store later")]
    [InlineData("Go to bed.", "Go:bed")]
    [InlineData("Go back to bed.", "Go:bed")]
    [InlineData("Switch to decaf.", "Go:decaf")]
    [InlineData("Show me the money.", "Go:money")]
    [InlineData("Show me the numbers.", "ShowNumbers:")]
    [InlineData("Take me to the airport.", "Go:airport")]
    [InlineData("Search me.", "Search:me")]
    [InlineData("Search the house.", "Search:the house")]
    [InlineData("Google blue shoes.", "Search:blue shoes")]
    [InlineData("Look up the weather in Austin.", "Search:the weather in Austin")]
    [InlineData("Look up the number for me.", "Search:the number")]
    [InlineData("Type your name here.", "Type:Your name here.")]
    [InlineData("Close the Henderson account.", "Window:close|of=henderson account")]
    [InlineData("Quit Chrome.", "Window:close|of=chrome")]
    [InlineData("Go to the Smith wedding.", "Go:smith wedding")]
    [InlineData("Go to Chicago next week.", "Go:chicago next week")]
    [InlineData("Head to Costco.", "Go:costco")]
    [InlineData("Find it on the page.", "Find:it")]
    [InlineData("Find out who called.", "Search:who called")]
    [InlineData("Select committee.", "Click:committee")]
    [InlineData("Press release.", "Click:release")]
    [InlineData("Pick a card.", "Click:a card")]
    [InlineData("Check the calendar.", "Click:calendar")]
    [InlineData("Hit the road.", "Click:road")]
    [InlineData("Hit Send.", "Click:send")]
    [InlineData("Press Send.", "Click:send")]
    [InlineData("Choose Save As.", "Click:save as")]
    [InlineData("Select Yes.", "Click:yes")]
    [InlineData("Pick Maria.", "Click:maria")]
    [InlineData("Go to Room Three.", "Go:room three")]
    [InlineData("Switch to Plan B.", "Go:plan b")]
    [InlineData("Go to Dr. Patel.", "Go:dr patel")]
    [InlineData("Open Zoom five minutes early.", "Go:zoom five minutes early")]
    [InlineData("Maximize profits.", "Window:maximize|of=profits")]
    [InlineData("Minimize risk.", "Window:minimize|of=risk")]
    [InlineData("Kill Bill Volume Two.", "Window:close|of=bill volume two")]
    [InlineData("Write down the number.", "Type:The number.")]
    [InlineData("Type of thing.", "Type:Of thing.")]
    [InlineData("Type two diabetes.", "Type:Two diabetes.")]
    [InlineData("Type it up and send it over.", "Type:It up and send it over.")]
    [InlineData("I want to go to Chrome.", "Go:chrome")]
    [InlineData("Let's open a new tab.", "Keys:new tab")]
    [InlineData("You can close this window now.", "Window:close")]
    [InlineData("Yes, close this window.", "Window:close")]
    [InlineData("No, go back.", "Keys:back")]
    [InlineData("Sure, open it up.", "Go:it up")]
    [InlineData("Wait, scroll down.", "Scroll:down")]
    [InlineData("Make it more formal.", "Rewrite")]
    [InlineData("Question mark.", "Mark")]
    public void Looser_words_wait_until_Dilo_is_being_talked_to(string said, string withTheCommandKey)
    {
        Assert.Equal(CommandKind.None, Cold(said).Kind);
        Assert.Empty(CommandSteps.Split(said, openMic: true));
        Assert.Equal(withTheCommandKey, WithTheCommandKey(said));
        Assert.Equal(withTheCommandKey, Show(Commands.Parse(said, handsFree: true, openMic: false)));
        // By name it's the same as with the key.
        Assert.Equal(withTheCommandKey, Show(Cold("Dilo, " + char.ToLowerInvariant(said[0]) + said[1..])));
    }

    // Several steps in one breath: an order when the first step is one in plain words and the rest are about things on a computer.
    [Theory]
    [InlineData("Go to Chrome and close it.", "Go to Chrome | Close it")]
    [InlineData("Go to Chrome, open a new tab and type hello.", "Go to Chrome | Open a new tab | Type hello.")]
    [InlineData("Click Send and press enter.", "Click Send | Press enter")]
    [InlineData("Copy the selection, go to Word and paste it.", "Copy the selection | Go to Word | Paste it")]
    [InlineData("Type hello world and press enter.", "Type hello world | Press enter")]
    [InlineData("Type hello and send it.", "Type hello | Press enter")]
    [InlineData("Open Notepad and type hello world.", "Open Notepad | Type hello world.")]
    [InlineData("Go to Claude, to the QoreBit chat and type hello.", "Go to Claude | Go to the QoreBit chat | Type hello.")]
    [InlineData("Open alt tab and go next.", "Open alt tab | Go next in the switcher")]
    [InlineData("Scroll down and press enter.", "Scroll down | Press enter")]
    public void Several_steps_in_plain_words_are_an_order(string said, string steps) => Assert.Equal(steps, string.Join(" | ", CommandSteps.Split(said, openMic: true, ["QoreBit"])));

    [Theory]
    [InlineData("Go back and close the window.")]
    [InlineData("Go back, close the door.")]
    [InlineData("Scroll down, send it.")]
    [InlineData("Open the door and close the window.")]
    [InlineData("I want to go home and open a beer.")]
    [InlineData("I want to go to Chrome and open a new tab.")]
    [InlineData("Let's go to Chrome and open a new tab.")]
    [InlineData("Open Chrome and go to the store.")]
    [InlineData("Open your mouth and say ah.")]
    [InlineData("Maximize profits and minimize risk, that's the whole strategy in one line.")]
    [InlineData("In the kitchen, open the window.")]
    [InlineData("Go to the store, then go to the bank.")]
    [InlineData("Copy that, go ahead.")]
    [InlineData("Stop it, go back to bed.")]
    [InlineData("Yes, go to Chrome and close it.")]
    public void Talk_in_several_clauses_is_no_order(string said)
    {
        Assert.Empty(CommandSteps.Split(said, openMic: true));
        Assert.Equal(CommandKind.None, Cold(said).Kind);
    }

    [Fact]
    public void With_the_command_key_the_steps_are_as_before()
    {
        foreach (var said in new[] { "I want to go to Chrome and open a new tab.", "Go to Chrome and close it.", "Another window.", "To the QoreBit chat.", "In Claude, type hello." })
            Assert.Equal(CommandSteps.Split(said), CommandSteps.Split(said, openMic: false));
    }

    // Word for word a command, and also something one person says to another. These are left as commands on purpose:
    // nothing in the words tells the two apart, and they are what Dilo's own help tells people to say.
    [Theory]
    [InlineData("Go back.", "Keys:back")]
    [InlineData("Go forward.", "Keys:forward")]
    [InlineData("Scroll down.", "Scroll:down")]
    [InlineData("Scroll up, please.", "Scroll:up")]
    [InlineData("Can you scroll down a bit?", "Scroll:down")]
    [InlineData("Zoom in.", "Keys:zoom in")]
    [InlineData("Close this window.", "Window:close")]
    [InlineData("Can you close that window?", "Window:close")]
    [InlineData("Press enter.", "Enter")]
    [InlineData("Go to sleep.", "Sleep:")]
    [InlineData("Wake up.", "Wake:")]
    [InlineData("Stop listening.", "HandsFreeOff:")]
    [InlineData("Click the link in the description.", "Click:link in the description")]
    [InlineData("Click Subscribe.", "Click:subscribe")]
    [InlineData("Search for the keys.", "Search:the keys")]
    [InlineData("Open the file.", "None")]
    [InlineData("Go to the next page.", "Go:next page")]
    [InlineData("Open Sesame.", "Go:sesame")]
    [InlineData("Show numbers.", "ShowNumbers:")]
    [InlineData("Go to Target.", "Go:target")]
    [InlineData("Go back to Chicago.", "Go:chicago")]
    [InlineData("Switch to Verizon.", "Go:verizon")]
    [InlineData("Click Next.", "Click:next")]
    [InlineData("Click OK.", "Click:ok")]
    [InlineData("Click the red button.", "Click:red button")]
    [InlineData("Press the red button.", "Click:red button")]
    [InlineData("Hit the Like button.", "Click:like button")]
    [InlineData("Type the code they sent you.", "Type:The code they sent you.")]
    [InlineData("Search for flights to Denver.", "Search:flights to Denver")]
    [InlineData("Save the file.", "Keys:save")]
    [InlineData("Refresh the page.", "Keys:refresh")]
    [InlineData("Start typing.", "StartTyping:")]
    [InlineData("Press escape.", "Keys:escape")]
    [InlineData("Tab over to the next field.", "Tab")]
    [InlineData("Move it to the other monitor.", "Window:monitor other")]
    [InlineData("Copy the selection.", "Keys:copied")]
    [InlineData("Minimize this.", "Window:minimize")]
    public void Word_for_word_a_command(string said, string what) => Assert.Equal(what, Show(Cold(said)));

    [Theory]
    [InlineData("Open Teams?", "Go:teams")]
    [InlineData("Save changes?", "Keys:save")]
    [InlineData("Go back?", "Keys:back")]
    [InlineData("Close this window?", "Window:close")]
    [InlineData("Scroll down?", "Scroll:down")]
    [InlineData("So, open Teams?", "Go:teams")]
    public void A_question_is_no_order_unless_its_asked_of_Dilo(string said, string withoutTheMark)
    {
        Assert.Equal(CommandKind.None, Cold(said).Kind);
        Assert.Empty(CommandSteps.Split(said, openMic: true));
        Assert.Equal(withoutTheMark, Show(Cold(said.TrimEnd('?') + ".")));
        if (!said.StartsWith("So", StringComparison.Ordinal)) Assert.Equal(withoutTheMark, Show(Cold("Can you " + char.ToLowerInvariant(said[0]) + said[1..])));
    }

    // While numbers are on the screen or the window switcher is open, Dilo has asked a question: the answer counts.
    [Fact]
    public void An_answer_to_Dilos_own_question_counts()
    {
        Assert.Equal("Number:7", Show(Commands.Parse("Seven.", marksShown: true, handsFree: true, openMic: true)));
        Assert.Equal("Hide:", Show(Commands.Parse("Hide numbers.", marksShown: true, handsFree: true, openMic: true)));
        Assert.Equal("Window:switcher next", Show(Commands.Parse("Next.", handsFree: true, switcher: true, openMic: true)));
        Assert.Equal("Window:switcher select", Show(Commands.Parse("Select.", handsFree: true, switcher: true, openMic: true)));
        Assert.Equal(CommandKind.None, Cold("Seven.").Kind);
        Assert.Equal(CommandKind.None, Cold("Next.").Kind);
    }

    [Theory]
    [InlineData("Open Chrome.", true)]
    [InlineData("open chrome", false)] // no capital, no name: "open bar" looks the same
    [InlineData("Open the chrome window.", true)] // "the … window" is a thing on a computer
    [InlineData("Go to. Chrome.", true)] // a pause after "to" is no full stop
    [InlineData("Open. Bar.", false)]
    [InlineData("Switch to Monday.", false)] // a day has a capital too
    [InlineData("Open Monday through Friday.", false)]
    [InlineData("Show Tom the door.", false)]
    [InlineData("Select Maria for the job.", false)]
    [InlineData("Go to my inbox.", true)]
    [InlineData("Go to the window.", false)]
    [InlineData("Open Chrome on the other monitor.", true)]
    public void A_name_is_what_makes_it_a_place_to_go(string said, bool counts) => Assert.Equal(counts, Cold(said).Kind != CommandKind.None);

    [Fact]
    public void The_persons_own_words_are_names()
    {
        Assert.Equal(CommandKind.None, Cold("go to core bit").Kind);
        Assert.Equal("Go:core bit", Show(Cold("go to core bit", ["Core Bit"])));
        Assert.Equal("Go:claude", Show(Cold("open claude", ["Claude"])));
    }

    [Fact]
    public void Nothing_in_the_list_is_slow_even_600_characters_of_it()
    {
        var work = new (string Name, Action<string> Run)[]
        {
            ("the dictation key", t => Commands.Parse(t)),
            ("the command key", t => Commands.Parse(t, handsFree: true)),
            ("numbers up, switcher open", t => Commands.Parse(t, marksShown: true, handsFree: true, switcher: true)),
            ("the open microphone", t => Commands.Parse(t, handsFree: true, openMic: true)),
            ("steps", t => CommandSteps.Split(t)),
            ("steps, open microphone", t => CommandSteps.Split(t, openMic: true)),
            ("tell", t => CommandSteps.Tell(t, "Claude")),
            ("line breaks", t => Commands.LineBreaks(t)),
            ("then enter", t => Commands.BeforeEnter(t)),
            ("spoken marks", t => SpokenMarks.Apply(t)),
            ("delete", t => DeletePart.Parse(t)),
            ("repeats", t => Repeats.Parse(t[..60], Commands.Parse("Scroll down", handsFree: true))),
        };
        // Each thing said, over and over up to 600 characters (the most Parse reads): a long sentence that keeps starting like a command.
        var texts = Corpus.Select(said => { var t = said; while (t.Length < 600) t += " " + said; return t[..600]; }).ToList();
        foreach (var (name, run) in work)
        {
            foreach (var text in texts.Take(40)) run(text); // the first runs also compile the patterns
            var watch = new Stopwatch();
            foreach (var text in texts)
            {
                // The best of a few: a pause of the machine's own isn't the pattern's. The speech engines are tested at the
                // same time and take every core for a while, so a slow try waits a moment before the next one.
                var best = double.MaxValue;
                for (var i = 0; i < 6 && best > 5; i++)
                {
                    if (i > 1) Thread.Sleep(40 * i);
                    watch.Restart();
                    run(text);
                    best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
                }
                Assert.True(best < 25, $"{name} took {best:F1} ms on “{text[..50]}…”");
            }
        }
    }
}
