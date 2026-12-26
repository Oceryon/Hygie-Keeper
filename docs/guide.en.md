# User guide

*[Ce guide en français](guide.md).*

The same principle everywhere: Hygie looks, shows, then waits for your decision. Analyzing never changes anything.

A few names stay in French whatever the language: the folders Hygie creates on your disks ("Rangé", "Anciennes versions", "Repris de…"), its logs, and what Windows itself writes in French.

## Finding your way

- **Search**: Ctrl + K, then a few letters. The search finds pages, tabs, settings and categories, whatever the accents or the order of the words. Arrows and Enter are enough.
- **Filter** the list on display: Ctrl + F.
- **Read** the page again: F5.
- **Go back** to the previous page: Alt + Left. **Move** to the next tab: Ctrl + Tab.
- **Enlarge** or shrink the display: Ctrl + Plus, Ctrl + Minus; Ctrl + 0 goes back to the Windows text size. When room runs out, the menu shrinks to its icons: hover over them to read their names.
- The number next to Updates says how many pieces of software have a newer version, Hygie included; the one next to Home, the suggestions waiting for an answer; the one next to Monitoring, what you have not seen yet.
- **Pin**: the pin at the top right of a page keeps it at the top of the menu.
- **More**: in a long row, a tab you have never opened in a month goes under "More". A right-click on a tab puts it away or keeps it; Settings, "Always show every tab", brings them all back.
- Hygie's rights are shown under its name. With ordinary rights, whatever affects the whole PC is grayed out, and "Restart as administrator" unlocks it.

### Simple display

![Four large buttons instead of the menu](images/en/simple.png)

For a parent, a child, or busy days. Settings, Application tab, "Simple display": the menu gives way to four buttons. "Is everything all right?" looks at the state of the PC, "Something isn't working" and "I may have been scammed" open the page on the same subject, "Find a file" looks everywhere it may still be. When a relative has suggested steps through the family folder, they are shown there first. "Back to the start" stays at the top of every page; "Show everything" brings the menu back. Nothing is forbidden, only put away.

## Where to start

1. **Home**, "Check everything": disks, memory, graphics driver, updates, protections, known vulnerabilities, possible cleanup, startup, registry. The button on each line leads to the page where you can act.
2. **Home**, Suggestions tab: answer each one. "In a month" puts it off, "Stop offering" silences it, "Cancel" undoes your last answer.
3. **Settings**, Cleanup tab: choose a day and a time, Hygie takes care of the rest every week.

## The pages

### Home

![Home in the light theme](images/en/accueil-clair.png)

"Check everything" goes over disks, hardware, updates of software, Windows and Hygie itself, cleanup, startup and registry, without changing anything. After the first time, Hygie makes the round by itself every day; the state of the PC stays on display from one opening to the next, with its date; waiting updates are shown there even without checking anything. Below: disk usage, space freed, suggestions, events, then the drives (a click opens their map) and the Windows tools for restore points, old updates and the component store.

#### Suggestions

![Suggestions](images/en/suggestions.png)

Five at most, the most useful on top. Hygie offers, it checks nothing for you: old downloads are chosen one by one and go to the Recycle Bin. A program whose last opening Windows does not know is never called unused.

### Something isn't working

![No sound: the cause and the fix](images/en/depannage.png)

No sound, a microphone nobody hears, a black camera, no Internet, Bluetooth, the printer, a USB stick the PC ignores. Choose what isn't working: Hygie looks in order at what may prevent it, and names the first cause it finds. The button next to it fixes it (turning the sound back on, restarting a service, turning on Bluetooth) or opens the right Windows page. Looking changes nothing; fixing waits for your click.

At the bottom, "What Hygie can't see": the mute button of the headset, the camera cover, a cable that only charges. When Windows has nothing unusual, that is often where it is.

#### Since when?

![What changed before the sound stopped working](images/en/depuis-quand.png)

"It worked yesterday." Say when the trouble started and what is wrong: Hygie shows what changed in the four days before, from Windows' own records, whether Hygie was running or not. Drivers, updates, programs installed or removed, services, and what Hygie did itself. What relates to the trouble comes first, with a way to try without it.

Two close dates prove nothing. Undo a single thing, see whether it helps, then move on to the next. Some programs only record the day they were installed, not the time.

#### A lost file

![One file searched for everywhere at once](images/en/fichier-perdu.png)

Deleted, moved, or never saved: type a word of its name. Hygie searches your folders, the Recycle Bin, your backups, Windows File History and what Word, Excel or your text editor keep on their side, all at once; as administrator, also the earlier versions of the disk that Windows takes from time to time. With nothing typed, it shows what was recently thrown away or set aside.

"Give back" copies the file to its place, or next to it if another one is there. "Elsewhere…" chooses a folder. The copy that was found stays where it is. For a file that lived in OneDrive, also look in its online recycle bin: it keeps for thirty days what was deleted from another device.

**You remember what it says, not its name?** "A word written inside" looks in the documents and pictures of Documents, the Desktop and Downloads, and in the screenshot and scan folders of Pictures. Windows reads the pictures itself, on this PC. The first search takes a few tens of seconds, the next ones are immediate as long as Hygie stays open. On a pale or tilted scan, a letter is sometimes misread: try a single word, or a shorter one.

#### Damaged files

![Files that will no longer open](images/en/fichiers-abimes.png)

A power cut, an interrupted copy, a tired disk: a photo can get damaged with nothing to tell you, then replace the good one in your backup. "Check my folders" reads your photos, videos and documents and shows those that are empty, cut short or altered. "Check a folder…" does the same for an external disk.

"Give back the good copy" appears if your backup, plugged in, holds a healthy version: it is placed next to the other one. Open it before discarding anything.

Hygie checks the structure of the files, not what they show: a subtle flaw can escape it. A password-protected file does not count as damaged. If many become unrecognizable at once, the page says so separately, because software that holds files to ransom leaves that trace.

#### A stubborn file

![A document held by a program, and bearing the wrong name](images/en/fichier-qui-resiste.png)

It won't delete, rename or open. Choose it or drop it on the page: Hygie says which program is holding it, whether its name lies about its content, whether it is too long for Windows, whether it exists only online or is empty, and what opens it.

"Ask it to close" does the same as clicking the program's cross: it offers to save your work. Hygie never forces it. If a document turns out to be a program in disguise, Hygie says so and does not offer to give it its real name back.

#### A scam

![What happened, then the steps in order](images/en/arnaque.png)

A fake technician, a fake virus alert, a bank transfer: it happens to everyone, and the sooner you act, the easier it is to repair. Check what happened. Hygie puts the useful steps in order, the bank first if money is at stake, and keeps your ticks. A mere page that tries to scare you takes only three.

Below, "What arrived on this PC" since the day you choose: remote control programs, installed programs, downloaded files, extensions, sites allowed to alert you. Hygie does not know what you wanted: it is up to you to recognize each line. An empty list does not prove that all is well.

The phone number for blocking a card and the 17Cyber site are French services. Elsewhere, your bank and the police of your country will do.

#### Test the hardware

![A used PC, before paying for it](images/en/materiel.png)

Before you buy a used PC, or while a new one can still be returned. "Look at this PC" says whether Windows is activated, what the battery and the disks are worth, which devices are in error, and whether the PC still belongs to a company or a school, which could lock it at the next reinstallation. As administrator, the wear of the disks is added.

The rest is seen and heard: pages of a single color to find a dead pixel, each key of the keyboard, a note on the left then on the right, your voice played back. Note "Works" or "Fault", add your notes, and keep the record: it says what condition the PC was in that day.

#### Ask for help

People who help always ask the same questions. Describe the problem in your own words, "Prepare the text": Hygie adds the PC sheet, the failures of the month and what has changed. The names of people, PCs and networks are removed when it recognizes them. Read it over, correct it, then copy it or save it: Hygie sends it to nobody.

### Cleanup

"Analyze" weighs each category, "Clean" asks for confirmation. The boxes checked in advance only concern what comes back by itself; your choices are remembered. An open file is left in place and counted.

Emptying a browser's cache out of habit does not make the PC faster: it fills up again from the first visits.

#### Registry

Entries that point to a file that can be verified as missing. This is tidying: Windows will not be faster afterwards. A backup is taken before each removal and is restored from History.

The "Missing PATH folders" family removes, from the list of folders where your account looks for commands, those that no longer exist, often left by an old version of a program that winget updated. Only that folder goes, the rest of the PATH stays written as it was; the machine's own is never touched. The folders that .NET and npm declare before creating them are left alone.

#### Development

![Neglected projects and what can be rebuilt](images/en/developpement.png)

For those who write code. "Look for my projects" finds the ones you have not touched for three months (adjustable) and what your tools rebuild by themselves: npm modules, build outputs, Python environments. A folder is only offered if the file that lets it be rebuilt sits next to it, if git does not track it and if it holds no database. Everything goes to the Recycle Bin.

Under each project, what exists only on this PC: changed files, commits not pushed, no remote repository. Read it before throwing away a whole old project.

- **Worktrees**: those copies of a repository that tools such as Claude Code create and forget. Hygie copies the git command that removes them; git refuses it if unsaved work remains there.
- **Linux and Docker disks**: they grow and never shrink by themselves. "Shrink" gives Windows back the space already freed inside (administrator rights needed).

### Disk space

![Map of the disk](images/en/espace-disque.png)

Choose a drive or a folder, then "Analyze". Thirteen tabs, the last four described further down:

- **Map**: each folder takes the area of its weight. A click goes in, the arrow at the top comes out, a right-click opens it in File Explorer.
- **Folders** and **Types**: the same thing as a list, and by kind of file.
- **Large files**: the hundred heaviest, to check for the Recycle Bin.
- **Duplicates**: files with identical contents, verified by fingerprint, from 1 MB up. The first of each group is the one to keep: outside Downloads, stored in Pictures, Documents, Videos, Music or the Desktop rather than elsewhere, not named "copy", the oldest. Windows, programs and their data are not looked at, neither here nor in "Similar photos": they keep several copies of the same file on purpose.
- **Similar photos**: the same photo resized or recompressed, grouped around the best version.
- **Empty folders**: those that hold nothing, subfolders included.
- **What has grown**: what each folder of your profile and of the programs has taken or given back since a past date. Hygie weighs them once a day; a double-click opens the analysis of the folder.
- **Tidy up**: the files lying around in Downloads or on the Desktop, sorted by kind into a single folder, "Rangé", in the same place.

![Tidying up Downloads](images/en/ranger.png)

"Tidy up" deletes nothing. The preview shows each file and its destination before moving it; folders, shortcuts and what Hygie does not recognize stay in place, as does what has just arrived, according to the age you choose. Programs are unchecked to begin with: a shortcut that leads to one of them would no longer find it. "Undo the tidying" puts each file back where it was, except those you have moved in the meantime.

#### Without deleting

![Compressing a game, setting a folder aside](images/en/sans-rien-jeter.png)

**Compress a game or a program.** Windows can pack its files more tightly; they stay in place and open as before. "Weigh the installed programs" first estimates what each would give back, from a few pieces: a game already compressed in its own way gains almost nothing. An update rewrites the files uncompressed; just do it again. For a recent game that loads its data straight from the SSD (DirectStorage), better do without. "Put back as before" undoes everything. Programs in Program Files require administrator rights.

**Set a big folder aside.** Hygie copies it to another disk, reads every file back and compares it, then offers to send the original to the Recycle Bin; the space is freed when you empty it. "Bring back" copies it to its place. Only one copy is then left, on that disk: this is not a backup. And if it was in your backup, it will disappear from there after the delay you set; Hygie reminds you first.

What does not fit in the Recycle Bin is not sent there: Windows would erase it for good.

#### Disk to empty

![What exists only on an old disk](images/en/disque-a-vider.png)

Before erasing, giving away or throwing out an old disk or a USB stick. "Compare" reads its files and looks for them on this PC, and in your backup if it is plugged in, by their content: a renamed file is recognized. What exists only there is shown, folder by folder. "Recover the ticked ones" copies them to Documents and reads each copy again. The disk is not changed.

Read the lines under the result before erasing: what could not be read, the Windows and software folders left aside, and the files that will have only one copy left. Above 4 MB, a file of the same size and date is compared on eight pieces; the "Compare every byte" box reads everything, much more slowly. Then format the disk without "Quick Format".

#### Photos by date

![Loose photos, by year](images/en/photos-par-date.png)

Years of photos in a single folder. Choose it, "Look at this folder": Hygie offers one folder per year and one per month, in the same place. The date comes from the photo, or else from its name ("IMG_20240714"). When neither gives it, the photo goes under "Uncertain date", unchecked: the date of the file is often that of a copy.

The video of a live photo and its edited versions follow their photo. Subfolders do not move. "Undo the tidying" puts each photo back where it was, except those you have moved since.

#### Change disk

![Pictures and Videos on another disk](images/en/changer-de-disque.png)

The Windows disk is full and another disk of the PC has room. "Move" copies the folder, reads every file back, then gives Windows its new address: File Explorer and your programs follow. The old copy goes to the Recycle Bin if you agree. "Bring back" does the reverse.

Hygie refuses an external disk (once unplugged, Windows would no longer find your documents), a folder OneDrive takes care of, and the disk your backup already goes to. First close whatever is using the folder. A program that had noted the old location may ask you again where its files are.

### Prepare a file

![Four files, three things to do with them](images/en/preparer-un-fichier.png)

Choose your files or drop them on the page. The original never changes: the result is placed next to it.

- **A picture that opens everywhere.** A photo from an iPhone (HEIC), a picture from a website (WebP) or a screenshot (PNG) becomes a JPEG. For HEIC, Windows needs two extensions from the Microsoft Store; the page names them if they are missing.
- **Lighter photos.** For an email, for an online listing, or almost the same. A photo that is already light is left as it is.
- **All the scans in a single PDF.** One A4 page per picture, in the order of the list. A PDF can be one of them: its pages become pictures, and their text can no longer be copied.

The copy keeps the date of the photo and loses the place where it was taken.

### Programs

![Programs](images/en/programmes.png)

The "Suggestion" column says which programs deserve a look, and hovering says what the opinion rests on: uninstaller gone, version abandoned by its publisher, not opened for more than six months, duplicate use, two versions present. Components (drivers, libraries) are marked and never called useless.

- "I'm keeping it" silences the opinion.
- "Uninstall" runs the program's own uninstaller, then offers to remove what it leaves. Check several lines to do them one after another: each opens its window, and the next waits until the previous one has finished.
- "Program not in the list…" removes a program copied by hand or whose uninstaller is gone. Choose its folder: Hygie shows what goes with it (shortcuts, settings), and what it recognized only by name stays unchecked. It refuses if the program is open, if it has its own uninstaller, or if the folder holds another one. Folders and shortcuts go to the Recycle Bin.
- An empty "Opened on" means that Windows knows nothing about it, not that the program is of no use.
- "What it takes up" adds up the program and everything it keeps elsewhere, with a button to open each folder. Hygie shows, without deleting anything: these folders also hold settings and work. For Claude, the details go down to the conversations and worktrees of Claude Code.
- Applications that their publisher distributes directly, such as Claude, are in the list; those from the Microsoft Store have their own tab, and the search says so when what you are looking for is there.
- The floppy disk icon exports the list on display for a spreadsheet.

#### Before / after

![What an installation added](images/en/avant-apres.png)

An installer rarely announces everything it puts in place. Before you install something, click "Record the PC's state"; afterwards, "Compare". Hygie first shows what now starts by itself (startup, tasks, services), then the programs, browser extensions and Windows settings that have changed. "Turn off" is undone with one click and uninstalls nothing. Before a software update, Hygie records the state by itself.

The **Extensions** tab gathers those of your browsers: who added them, and which pages they can read. "All pages" includes what you type; that is normal for an ad blocker, less so for a game. Removal takes place in the browser, the only one that can take them out cleanly: "Manage in the browser" opens it and copies the address of the right page.

The **Notifications** tab shows the sites that were once given the right to show messages at the bottom of the screen, even when you are not on them. A mailbox makes good use of it; so does a fake virus alert. The right is removed in the browser: "Remove in the browser" opens it and copies the address of the right page.

The **Right-click** tab shows what programs add to the right-click menu of File Explorer. An entry whose file is gone slows down the opening of the menu: hide it. "Hide" uninstalls nothing and asks for no rights; File Explorer takes it into account the next time it opens, and "Put back" restores it. On Windows 11, most of them can only be seen after "Show more options".

#### Startup

Unchecking disables without deleting, like Task Manager; checking again is enough to go back. For a service, "Manual" is the safe setting: it starts when a program needs it. As administrator, the tab also gives the length of the last startup and the programs that Windows noted as slow.

"The latest startups" says whether the PC starts more slowly than before, and since which day. Hygie compares several startups on each side: a single slow one, after an update, does not count. "What changed that day" opens "Since when?" at that date.

"Leftovers from uninstalled programs" shows the services, drivers and tasks that Windows keeps although their program is gone. "Delete" first takes a copy, kept in the backups folder: a double-click on the .reg file puts a service back at the next restart, and Task Scheduler imports the .xml file.

### Updates

**Software**: what winget knows. The list is read again by itself after half an hour, without touching what you checked; the time of reading is written above. Once the database of the Security page has been fetched, those that fix a known vulnerability come first; "Check what fixes a vulnerability" selects them in one go. "Follow" updates them by itself, on the day and at the time chosen at the bottom of the page, or every day. "Reinstall…" is for when the new version has changed installer. Microsoft Edge cannot be checked: it updates itself, sometimes a few days after winget announces the version. "Stop after this one" lets the current installation finish.

So as not to think about it any more, three settings at the bottom of the tab, off to begin with:

- **Follow everything**: all software, except what you set aside. The firmware of the motherboard is never part of it, unless you follow that one itself.
- **Wait until the PC is free**: ten minutes without keyboard, mouse or full screen. After four hours, the run goes ahead anyway.
- **Spare open software**: their update waits for the next run, instead of closing them before your eyes.

A version refused by its installer is tried again once a week. "Remove missing ones" takes off the list the software you have uninstalled.

**Drivers**: at the top, the drivers of your hardware that do not come from Windows, with their version and the download page of their manufacturer; "Catalog" opens Microsoft Update's own page on that hardware. "Look for the latest versions" asks Microsoft's catalog for the latest and, for an NVIDIA card, NVIDIA; a version newer than yours stands out in color. AMD and Intel do not let a program read their site: open their page, it sometimes has something newer than the catalog. When the catalog has something newer, "Install" takes it: Hygie checks that the file is the one Microsoft announces, creates a restore point, and Windows installs it if it suits your hardware (administrator rights required). What Device Manager reports in error appears under the list, explained in words; a device without a driver joins the list too. At the bottom, the drivers that Windows Update offers, with a restore point first.

**Old drivers**: the versions that an update has replaced and that Windows keeps all the same. Removing them changes nothing to the drivers in use; you will no longer be able to go back to those versions from Device Manager.

**Windows Update**: the Windows updates that still fail, with what their error means, then the history. An update that succeeded later, was replaced by a newer one or is already contained in your Windows no longer counts. "Look for what is pending" asks Windows Update what it has in store (it may take a minute). When an update keeps failing, "Repair Windows files" runs DISM, then the system file checker: allow from ten minutes to half an hour, sometimes more than two hours. You can change page, but leave Hygie open to read the result. As administrator, progress and conclusion are written on the page; otherwise, the tool opens its own window.

**Windows version**: yours, and until when Microsoft fixes it. Windows Update installs the next one; Hygie prepares and compares.

![What the new version changed](images/en/version-windows.png)

- **Before**: the steps in order. Space, a copy of your files, the disk key, devices already faulty, what Windows itself says about this PC.
- **After**: settings that went back, with a button to restore them, protections that were turned off, devices that stopped working, what appeared. Hygie compares with the state it notes every week while it runs; "Record the PC's state" does it right away.
- **Going back**: Windows allows it for ten days. The deadline is written, and the button opens the page that does it. Emptying "Windows.old" puts an end to it.

**Hygie Keeper**: Hygie itself. It looks for a new version every day and installs it on its own, with its window put away, if it opens as administrator; otherwise it tells you once. Either can be turned off. "Install version…" downloads it, checks that it really comes from its author, then Hygie closes and opens again. If it is in the middle of something, it asks you to wait. You also get there from the version number, at the bottom left, and from the icon near the clock.

### Optimization

- **Diagnosis**: throttled memory, old driver, TRIM, power mode, laptop battery, hibernation, screen set below its refresh rate or its resolution, network cable too slow, with what to do about it. Hibernation sets aside a file as large as a good part of the memory; without fast startup, turning it off gives back all that space.
- **PC sheet**: what the machine is made of, to copy when asking for help. It contains no serial number, no user name and no address.
- **Windows**: ads, diagnostic data, visual effects. Unchecking restores the previous state.
- **Games**: game settings, and a session that closes the programs you choose, then opens everything again at the end.
- **Printers**: the queues of each printer. A document that stays "pending" without ever leaving often blocks the whole queue: "Unblock printing" stops the print service, erases everything that is waiting and starts it again (administrator rights required). A printer that no longer exists can be removed.
- **Sleep**: for a PC that wakes up by itself. The devices allowed to wake it, and the wake-ups of the last month with what caused them. "Stop waking" takes this right away from a mouse or a network card (administrator rights required); a timer is turned off in the power options.

#### Disks and sticks

![Speed, real size and reading back](images/en/disques.png)

Three tests, on the stick or the disk you choose:

- **Its speed**: one gigabyte written then read back, and the time it would take to copy 10 GB of photos to it.
- **Its real size**: some sticks sold cheaply announce ten times what they have. They accept everything, then lose the files. Hygie fills the free space, reads it back and erases it. To be done on a new, empty stick: if it lies, the test may overwrite what it holds. Allow one to several hours. The Windows disk is not eligible.
- **What it holds**: every file read to the end, without changing anything, to know what an old disk still gives back.

#### Battery

On a laptop, the Diagnosis also shows the wear of the battery: the share of its original capacity it still has, and its charge cycles. "Full report" opens the one from Windows.

### Security

![Known vulnerabilities of the installed software](images/en/securite.png)

Hygie does not look for viruses: your antivirus does. It looks at what would let them in. The number in the menu counts what calls for action: a vulnerability that attackers use, a missing protection, a weak point or an alert from the To identify tab.

- **Vulnerabilities**: "Look for vulnerabilities" downloads the public list of vulnerabilities (about 120 MB the first time, 7 MB a day afterwards), then compares it with the installed software. Each has its severity, the version that fixes it, and a button: "Update" if winget knows it, otherwise its line in Programs. "Ignore" accepts today's vulnerabilities; a new one will bring the software back. Below, the software that its publisher no longer fixes. For a .NET engine, Hygie says which installed programs still use it: with none, it can be uninstalled right away.
- **Protections**: what is in place and what is missing, restore points included. "Fix" asks for confirmation, and is undone in Harden. A BIOS more than a year and a half old is reported: manufacturers fix processor vulnerabilities there. Hygie gives the model and the version, and opens the manufacturer's support page; it sends nothing to it.
- **Harden**: Windows defenses that are off to begin with. "The motherboard installs nothing in Windows" stops the program that some BIOSes launch at every startup. With an antivirus other than Microsoft Defender, the Defender settings are not offered, they would have no effect.
- **Weak points**: what runs with full rights and that any program can replace, scripts included, or whose place is free to take because the program is gone. "Repair" gives the files back to administrators only.
- **To identify**: what acts without you starting it, and that Windows cannot attribute. Unsigned programs, services and drivers, scripts, hooks into Windows, redirected addresses, added certificates; as administrator, Defender's exclusions too. Most often, it is you or software you chose: "I know it" puts the line away. The orange triangle marks what honest software does not do, such as a program changed after it was signed or a hidden command.
- **Attacks**: what Windows and Defender have stopped in the last three months.
- **Network**: the folders and printers this PC shares, Remote Assistance, and the remembered Wi-Fi networks. No longer sharing a folder does not touch what it holds. An open Wi-Fi that the PC joins by itself is the riskiest: anyone can create a network with the same name. "On demand" stops it from reconnecting there by itself, without erasing anything. Forgetting a network also erases its saved password; Hygie never reads it. Networks on alert count in the menu's number.

![What starts by itself and that Windows cannot attribute](images/en/reconnaitre.png)

An empty list proves nothing: the database does not know all software, and recent entries are sometimes incomplete. Those it does not know are named at the bottom of the Vulnerabilities tab.

### Monitoring

![Monitoring journal](images/en/supervision.png)

Nearly fifty watchers note what happens and what changes: a program hogging the processor, a startup entry added, a protection turned off, a camera in use, a disk filling up. It is not an antivirus: it reports, it blocks nothing.

- **Events**: the journal, day by day, with filters. The gear on a line leads to the setting of its watcher.
- **Week**: the summary, from Monday to Sunday. What deserves a look, what has changed, what Hygie did; the arrows go back in time.
- **Month**: a page to read in one minute. Space taken or given back, software, failures, backups, and the one thing to do if there is one. Hygie tells you at the start of the month when the report is ready; "Copy the report" turns it into a text to paste into a message.
- **Connection**: Internet outages over a week, a month or a year, with their length, where the failure was and its cause when it is known.
- **Live**: processor, memory, network, active programs, health of the disks. "Why is it slow right now?" is for clicking while the PC drags: Hygie watches it for thirty seconds, then names what slows it down and says what to do. A program, an overwhelmed or tired disk, full memory, a driver, heat, power saving. When nothing stands out, it says so too. It closes nothing.
- **Watchers**: each one is turned on, set, and notifies or not; a whole theme is turned off in one go.
- **Crashes**: thirty days of crashes, by program, with what most often explains them and a button for what comes next (the drivers, the memory test, the program's folder); the sudden power-offs and blue screens of Windows, with what their code points to. When a program starts crashing, the page recalls what was installed or updated in the three days before: a lead, not a proof. On top, the services and drivers that fail at almost every startup; those of Windows are often harmless, and it says so.

![Summary of the week](images/en/semaine.png)

![Report of the month](images/en/mois.png)

![Internet outages](images/en/connexion.png)

![Settings of the watchers](images/en/veilleurs.png)

It only sees while Hygie runs. "Let it run in the background" sets the icon near the clock and the start with Windows in one go. On coming back from an absence, it compares with its last reference points and says what has changed.

The first run takes its reference points in silence. For the first few days, it learns: a quiet day does not mean it is broken.

**Internet.** Each outage is noted with its length and, if there is one, the connection that took over. From three in an hour, a single alert, then a summary when it is over. With a Starlink dish, Hygie also gives the cause, and tells you if the wind or a knock has moved it, with how to put it back; without a dish, Hygie never mentions it. The alert is shown on this PC only.

**Where is the failure?** During an outage, Hygie asks your router whether it is there. It answers: the line or the provider is at fault, restarting the router is unlikely to help. It is silent although it usually answers: it is the router. The Wi-Fi or the cable has dropped: it is at your place. The question does not leave the house. Outages from before version 1.38 do not have this answer. "Line or provider only" keeps just the ones to show to your provider.

The Connection tab goes back further than Hygie: Windows keeps more than a year of transitions, and Hygie takes the outages from them. "Copy the report" makes a list dated to the second, to attach to a complaint; the name of the network is not in it. An unplugged cable or a PC that is off do not count as a failure.

#### Internet: speed and usage

![Internet page](images/en/internet.png)

- **Speed test**: only when you click, about thirty seconds. Download, upload, latency and its variation, and the latency while the line is full, measured during the download: that is what makes a call stutter when someone downloads. The test exchanges meaningless data with Cloudflare, which sees the address of your router, and nothing else. Past tests stay, for comparison.
- **What used it**: what each program received and sent, over 24 hours, 7 or 30 days, by Windows' own count. For the well-known heavy users, the page says where to find their limit.
- **Windows updates**: Windows can send pieces of its updates to other PCs. To the PCs at home, it is useful; to strangers on the Internet, it is upload taken from your line. One button keeps the sharing at home (as administrator), another opens the speed cap in Settings.
- **Starlink dish**: the share of the sky seen as blocked, the latency and the losses, when Hygie knows it.

No "accelerator": the settings for TCP, Nagle or "reserved bandwidth" gain nothing on a current connection.

#### Devices

![Devices at home](images/en/appareils.png)

Who is connected to your network, by cable or Wi-Fi. "See who is there" calls each address on the network and shows what answers; a device that is off or asleep does not appear. The name shown comes from your router, when it knows it. Give each one your own: next time, an unknown one is marked "New".

Recent phones change their address on purpose from one network to another, and sometimes on the same one: one of them may therefore come back as new. If a device belongs to no one, change the Wi-Fi password on your router's page. Do this only at home; on a work PC, Hygie refuses.

#### Wi-Fi

![Wi-Fi, room by room](images/en/wifi.png)

With a laptop. Start near the router, type the name of the room, "Measure here", then go to the next one. After two or three rooms, Hygie says what would help: moving the router, adding a repeater halfway, changing channel, or nothing at all. On a desktop PC, it only tells what happens where it stands.

Windows only gives the Wi-Fi strength if location is allowed for desktop apps: the networks around you tell where you are. "Allow location" opens the setting; you can turn it off afterwards.

### Backup

![Backup page](images/en/sauvegarde.png)

Your personal folders copied to another disk, then kept up to date by themselves. Choose the disk, keep or remove the folders offered (Desktop, Documents, Pictures, Videos, Music, Downloads), the frequency, then "Start the backup". The first copy is made at once, with its progress; the following ones copy only what has changed.

- **One way only.** Nothing is ever deleted or changed on the PC. On the disk, a file changed or deleted on the PC is not lost: its previous version goes into "Anciennes versions" (old versions), sorted by date, for the time you choose.
- **Second place.** One more copy, elsewhere: a theft, a fire or ransomware often takes the PC and the disk plugged into it. Another disk, or a shared folder on the network.
- **External disk.** It is recognized even if its letter changes. Plug it in from time to time: the copy resumes within the hour. After more than a week without it, Hygie reminds you.
- **Encryption.** The page says whether the disk is protected by BitLocker. If it is not, whoever takes it reads your files: a button opens the Windows page where you choose a password. Locked, it is reported as such instead of being taken for absent.
- **Same disk.** A drive that shares the disk of your files protects against a slip, not against a failure: the page says so.
- **Found elsewhere.** Many programs keep their files outside your folders: saved games, Thunderbird mail, Outlook archives, sticky notes, iPhone backups. The page shows the ones it knows that are not copied; "Add" takes them. When you restore on another PC, they arrive in Documents, "Repris de…" (taken from…); the read-me file on the disk says where each one comes from, so that you can put it back in its place.
- **Getting a file back.** "Find" tab: type part of its name, choose the version, "Give back to the PC". It returns to its folder; if a file of the same name is still there, the old version is placed beside it with its date in its name. "Elsewhere…" chooses another folder. Without a search, the page first shows what is no longer on the PC.
- **Without Hygie.** "Open the backup": these are ordinary files, to copy by hand from any PC.
- **Check.** Once a month, after a copy, Hygie reads back a share of the files at random and compares them with the originals that have not changed. A copy that is unreadable or different is reported, with its name.
- **Big change.** If at least two hundred files, and a quarter of a folder, have disappeared or changed since the last copy, Hygie leaves the copies alone and asks whether you meant it. New files are copied all the same. Files merely moved elsewhere do not count. If about twenty of them suddenly get a second extension, that is the mark of a program that holds files hostage: unplug the backup disk, then follow "A scam".
- **Try it.** Once a year, Home offers a trial: five files taken at random, given back in a separate folder, that you open yourself. A disk can give back the right bytes of a photo damaged long ago; only you can see it.
- **Stopping.** "Pause" suspends the copy; "Stop backing up" removes the scheduled task, and leaves the copies already made on the disk.

#### Online

OneDrive and its like sometimes leave only the name of a file on the PC, with a small cloud. The backup cannot copy it: if the account is lost or emptied by mistake, nothing is left. The tab shows them by folder. Check the ones that matter, "Bring back what is ticked", and the next backup takes them; you can then free them up again. Hygie refuses if the disk does not have the room.

#### Phone

![New photos, month by month](images/en/telephone.png)

Plug in your phone, unlock it and accept what it asks: "Allow" on an iPhone, "File transfer" on an Android. "Look for new photos", then "Copy". They are stored in Pictures, in a folder named "Téléphone", one folder per month; "Change…" picks another. The card of a camera works too.

Nothing is removed from the phone. A photo you later throw away on the PC does not come back: Hygie remembers what went through. A copy that arrived incomplete is set aside and made again next time.

#### Disk key

![Is the recovery key safe?](images/en/cle-du-disque.png)

Windows often encrypts the disk of a recent PC (BitLocker). That is a good thing, until the day it asks for a 48-digit key, after a change of motherboard or BIOS. The tab says which disks are encrypted, and whether their key is safe.

- **Write it** to a USB stick, another disk or a network folder. Hygie refuses the disk this key is meant to open: when the day comes, it would be locked inside. Then store it away from the PC.
- **Check a copy** you already have, on paper or in your Microsoft account: type the first eight characters of its identifier.

Hygie never shows the key and keeps nothing of it. Windows only gives it to an administrator.

#### New PC

![Restoring a PC from its backup](images/en/pc-neuf.png)

Once a day, the backup writes down in a notebook the installed software, the Windows settings in place and those of Hygie. No password, no license key. On a new PC, or after reinstalling Windows:

1. Install Hygie, plug in the backup disk, open Backup, "New PC" tab.
2. Check the software to put back: winget downloads it from its publisher. What it does not know is named, for you to take care of.
3. Put back the Windows settings, then those of Hygie, if you want them.
4. Give back the files, in their latest version. A file already there is never replaced; if you stop, starting again picks up where it left off.

The backup itself remains to be set up on the new PC. "Save this PC's notebook…" makes a file to take away, without a backup.

#### Family

![The PCs at home](images/en/famille.png)

To keep an eye on the PCs at home without going to see them one by one. Each drops a small summary into a folder you already share: on another PC, a storage box or the router. Its free space, the age of its backup, and the points to look at, nothing else: "What this PC drops, word for word" shows the exact text. Hygie can tell you, once a week at most, when another PC is no longer backed up or is short of space.

If one of you lives elsewhere, an online shared folder (OneDrive or another) will do: that service then carries the summaries.

**Helping each other from afar.** Whoever has a problem picks it from a list, then "Ask". The other PCs see it. Whoever helps ticks up to six steps (restart, plug in the backup disk, run the updates, call them…); they appear as large buttons for the other person, who does them and ticks what is done. Hygie takes control of no PC, and no step asks for a password, a payment or a program to install: if someone asks for one, it is not your family. A request goes away after two weeks.

Hygie sends nothing itself and no PC controls another. "Stop taking part" takes back this PC's summary and leaves those of the others.

#### Papers

![Invoices, warranties and licenses](images/en/papiers.png)

The invoice you look for on the day something breaks. "Add a purchase" asks for a name, a date and the length of the warranty; "Add this PC" fills in its model and serial number. "Add a paper…" copies the invoice or the photo of the label next to it. Hygie warns you forty-five days before the end: there is still time to have it repaired.

They are ordinary folders, in Documents, "Papiers du PC": they open without Hygie and go with your backup. Nothing leaves this PC.

Below, "Search in these papers" finds a shop, an amount or a serial number, even on an invoice you photographed.

#### Bookmarks

![The bookmarks of each browser](images/en/favoris.png)

The sites you have kept sit in a file nobody thinks of copying. Hygie puts those of Chrome, Edge, Brave, Vivaldi, Opera and Firefox in your backup when they have changed, and keeps the last twelve states of each. "Save them now…" writes them where you like.

To take them back, in any browser: bookmarks menu, "Import", then "HTML file". Passwords and history are not in there, and Hygie never writes in a browser. Firefox makes its own copy once a day: a bookmark from this morning may wait until tomorrow.

#### Rescue

![The repair tools, the USB drive and the sheet](images/en/secours.png)

The day Windows no longer starts, Hygie will not open either. Three things are prepared beforehand:

- **Windows' repair tools.** After three failed starts, Windows opens its tools by itself, if they are turned on. If they are not, a button turns them back on (as administrator).
- **The rescue USB drive.** The Windows tool prepares it. It needs a drive of at least 16 GB, and erases everything on it. Make it again every year.
- **The sheet.** One page to print, made for this PC: which key to tap, where the recovery key is, where your copies are, and in what order to try things. The lines are filled in by hand. Do not write the digits of the recovery key on it.

### Privacy

![Who uses the camera and the microphone](images/en/vie-privee.png)

#### Who is watching, who is listening

Windows notes which program uses the camera, the microphone or your location, and when: Hygie reads that register, without opening or listening to anything. At the top, what is using them right now; below, each device with its latest uses. "Set in Windows" opens the right page of Settings. Desktop programs have only one switch for all of them; Microsoft Store apps each have their own.

Further down, the browser extensions that read every page you open, typed passwords included. An ad blocker or a password vault needs that; a shopping bar does not.

Spyware that has already taken over the PC can hide from this register: an empty list does not prove it is absent.

#### Traces

Recent documents, jump lists, histories and cookies. Cookies are unchecked, because they log you out of sites. Saved passwords are never offered.

#### Before sending

![What a photo and a document say beyond what they show](images/en/avant-d-envoyer.png)

A photo often keeps the place it was taken, sometimes right outside your home; a document, the name of its author and their company. Choose the files or drop them on the page: Hygie shows what they say. "Make the copies to send" places next to each one a copy without that information, ending in "(to send)". The picture is not recompressed and the original does not change.

Hygie cleans JPEG, PNG, HEIC, MP4 and MOV files, and Word, Excel, PowerPoint and LibreOffice documents; it reads PDFs but cannot rewrite them. Tracked changes and comments are part of the text: Hygie points them out, and it is up to you to accept or remove them. A face, a number plate or an address visible in the picture stays there.

#### Shredder

Overwrites, then deletes: no recovery. On an SSD, overwriting is not guaranteed, and the page says so; the real protection there is disk encryption (BitLocker).

#### Protected folders

Hides a folder and locks it with a password. It is a Windows permission rule: it stops the curious, not an administrator. "Encrypt" adds Windows encryption, with a mandatory backup of the key. Details and limits: [encryption study](etude-chiffrement.md), in French.

The password cannot be recovered: write it down. As a last resort, the page gives the command that lifts the lock of a folder.

#### Passing on this PC

![Ten steps, in order](images/en/ceder.png)

Before you give away, sell or throw out a PC: first what would be lost (files, online files, saved games and mail that the backup does not have, sign-in codes, licenses counted per computer), then the erasing, and finally your Microsoft account. The ticks stay from one time to the next. Hygie erases nothing: it opens the Windows page, and says which option to choose so that nothing can be found afterwards with ordinary software.

### History

![Summary of the space freed](images/en/historique.png)

Everything Hygie has deleted, file by file, with a search; the summary by month; the backups of the registry and of Task Scheduler, to restore with one click.

### Settings

Theme, language (French, English or Spanish), display size, simple display, icon near the clock, start with Windows, opening as administrator, scheduled cleanup, exclusions, detailed log, uninstalling.

## Frequently asked questions

**Hygie is in French, or the other way round?** It takes the language of Windows if that is French or Spanish, otherwise English. Settings, Application tab, "Language" picks one. A few texts stay in French either way: the logs, and what Windows itself writes in French.

**Virus alerts pop up at the bottom of the screen.** If they bear the name of a site, they come from it, not from your antivirus. Programs, Notifications tab: take that right away from it.

**A program worked yesterday, and not today.** "Something isn't working", "Since when?" tab: what changed in between is there, with a way to try without it.

**A file has disappeared.** "Something isn't working", "A lost file" tab, looks for it everywhere. Is it Hygie? History, Runs tab: look for a piece of its name. If it is not there, Hygie neither deleted it while cleaning nor sent it to the Recycle Bin. The Shredder, on the other hand, leaves no trace on purpose.

**Did the scheduled cleanup run?** Settings, Cleanup tab, and the bottom of Home. It catches up at the next startup if the PC was off, and never starts on battery.

**Did my backup run?** Backup page, or "Check everything" on Home. The summary of the last run is there, with what was left out (open file, folder not found).

**An old phone or a stick gives nothing.** "Something isn't working", "USB stick or disk": the most frequent cause is a cable that only charges.

**Protecting a folder from the cleanup?** Settings, Cleanup tab, "Exclusions".

**Why is the processor temperature not shown?** Windows does not give it without a special driver, and Hygie does not install one.

**Where is my data?** In `%LocalAppData%\Hygie`: settings, logs, backups, monitoring, detailed log. Nothing leaves it.

**Windows asks for approval for "PowerShell" during installation.** That is normal: the installation script is written in PowerShell, and it is the one asking. If there is nothing on the screen, a shield is probably blinking in the taskbar.

**Something went wrong.** `%LocalAppData%\Hygie\erreurs.log` keeps unexpected errors. To report it: [project issues](https://github.com/Oceryon/Hygie-Keeper/issues), in English or French. Read a log over before attaching it, file names may be in it.

**Uninstalling.** Through "Installed apps" in Windows or Hygie's Settings. Your data only goes if you ask for it, and uninstalling waits until the protected folders have been released.
