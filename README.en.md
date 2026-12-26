<p align="center">
  <img src="docs/images/en/banniere.webp" alt="Hygie Keeper: clean, tidy and watch over Windows 11, without deleting anything behind your back. Free and open source, no account, no statistics, no ads." width="100%">
</p>

<p align="center">
  <a href="https://github.com/Oceryon/Hygie-Keeper/releases/latest"><img src="https://img.shields.io/github/v/release/Oceryon/Hygie-Keeper?style=for-the-badge&label=Download&color=2563EB&labelColor=101A33" alt="Download the latest version"></a>
  <a href="https://github.com/Oceryon/Hygie-Keeper/actions/workflows/essais.yml"><img src="https://img.shields.io/github/actions/workflow/status/Oceryon/Hygie-Keeper/essais.yml?branch=main&style=for-the-badge&label=Tests&labelColor=101A33" alt="Status of the automatic tests"></a>
  <img src="https://img.shields.io/badge/Windows%2011-64--bit-2563EB?style=for-the-badge&labelColor=101A33" alt="Windows 11, 64-bit">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-GPL%203-2563EB?style=for-the-badge&labelColor=101A33" alt="GPL 3 license"></a>
</p>

<p align="center"><a href="README.md">Français</a> &nbsp;·&nbsp; <b>English</b></p>

Hygie puts in one application what usually takes four or five: cleaner, uninstaller, disk analysis, software updates, file backup, system monitoring.

It is written in French and speaks English: the application and its installer follow the language of Windows. So does its [guide](docs/guide.en.md). The change log and the code are in French.

<table>
<tr>
<td width="33%" valign="top"><b>Nothing goes without your approval</b><br><br>Preview, confirmation, log. The Recycle Bin or a backup wherever going back makes sense.</td>
<td width="33%" valign="top"><b>Nothing about your PC is sent</b><br><br>No account, no statistics, no ads. Every connection is listed in <a href="SECURITY.md#vie-privée">SECURITY.md</a>, with its reason.</td>
<td width="33%" valign="top"><b>No scary numbers</b><br><br>No score, no "1,247 problems found". An orphan registry entry is not a fault, and Hygie says so.</td>
</tr>
</table>

<p align="center">
  <img src="docs/images/en/tour.webp" alt="Animated tour of the Home, Disk space, Programs, Security, Monitoring, Privacy and Backup pages" width="820">
  <br><sub>The pictures show an invented PC.</sub>
</p>

## What it does

<table>
<tr>
<td width="42%" valign="middle">
<h3>Find yesterday's file</h3>
Your folders copied to another disk, kept up to date by themselves. Look for a deleted or damaged file by name, and bring back any of its versions. The current one is never overwritten.<br><br>
And the day the PC dies: on the next one, Hygie puts back the software you check, your settings and your files.
</td>
<td width="58%"><img src="docs/images/en/vue-retrouver.webp" alt="Backup page, Find tab: five files and their versions"></td>
</tr>
</table>

<table>
<tr>
<td width="58%"><img src="docs/images/en/vue-plantages.webp" alt="Monitoring page, Crashes tab: failing services and crashing programs, with the likely cause"></td>
<td width="42%" valign="middle">
<h3>Understand a failure</h3>
Nearly fifty watchers note what changes. When a program starts crashing, Hygie recalls what was installed just before, names the file involved and says what to try.<br><br>
It also shows what fails silently at every startup.
</td>
</tr>
</table>

<table>
<tr>
<td width="42%" valign="middle">
<h3>Know why it is slow, and who is watching</h3>
One button while the PC drags: thirty seconds later, Hygie names the program, the disk or the heat behind it.<br><br>
One page says who uses the camera, the microphone and your location, now and before.
</td>
<td width="58%"><img src="docs/images/en/vue-lenteur.webp" alt="Monitoring page, Live tab: the antivirus is busy with the processor and the disk, and will finish by itself"></td>
</tr>
</table>

<table>
<tr>
<td width="58%"><img src="docs/images/en/vue-mises-a-jour.webp" alt="Updates page: four pieces of software, two of them fixing known vulnerabilities"></td>
<td width="42%" valign="middle">
<h3>Let updates happen</h3>
All your software, or the ones you choose, at the time you want. Hygie can wait until you leave the PC alone, and spare what is open.<br><br>
Whatever fixes a known vulnerability comes first.
</td>
</tr>
</table>

<table>
<tr>
<td width="42%" valign="middle">
<h3>See where the space goes</h3>
A map of the disk, large files, duplicates, nearly identical photos, and what has grown since last time. Downloads tidied up by kind, with an undo.<br><br>
What you remove goes to the Recycle Bin.
</td>
<td width="58%"><img src="docs/images/en/vue-disque.webp" alt="Disk space page: map of folders by size"></td>
</tr>
</table>

<table>
<tr>
<td width="58%"><img src="docs/images/en/vue-famille.webp" alt="Backup page, Family tab: three PCs, one no longer backed up and one almost full"></td>
<td width="42%" valign="middle">
<h3>Watch over the family's PCs</h3>
Each PC at home drops a summary into a folder you already share. You see which one is no longer backed up or is short of space, without opening them one by one.<br><br>
Nothing goes over the Internet.
</td>
</tr>
</table>

<table>
<tr>
<td width="42%" valign="middle">
<h3>When something isn't working</h3>
No sound, no Internet, a silent printer: say what is wrong, Hygie names the cause and offers the fix.<br><br>
It also copies the phone's photos, unmasks a USB stick that lies about its size, tests a used PC and walks you through parting with yours.
</td>
<td width="58%"><img src="docs/images/en/vue-depannage.webp" alt="Something isn't working page: the sound is muted, a button turns it back on"></td>
</tr>
</table>

<table>
<tr>
<td width="58%"><img src="docs/images/en/vue-arnaque.webp" alt="Something isn't working page, A scam tab: what happened is checked, the steps follow in order"></td>
<td width="42%" valign="middle">
<h3>After a scam</h3>
A fake technician took control, a code went out. Check what happened: Hygie puts the steps in order and shows what has arrived on the PC since.<br><br>
And for a parent or a child, the simple display: four large buttons instead of the menu.
</td>
</tr>
</table>

Page by page, in detail: [user guide](docs/guide.en.md).

## What it refuses to do

- **Empty the memory.** Windows fills it on purpose; emptying it forces everything to be read again.
- **"Speed up" games or the connection** with miracle settings: no measurable gain.
- **Defragment the registry**, or empty the Prefetch folder: risk or slowdown, for nothing.
- **Touch saved passwords**, even when you erase your traces.

## Install

1. **[Download `Installer-Hygie-Keeper`](https://github.com/Oceryon/Hygie-Keeper/releases/latest)** and open it. It takes Windows 11, 64-bit.
2. Windows probably shows "Windows protected your PC": "More info", then "Run anyway". Windows does not know the publisher: a certificate it recognizes is paid for every year.
3. Accept the approval Windows asks for to write to `C:\Program Files\Hygie`.

Hygie then installs its new versions on its own, when its window is put away. If it does not open as administrator, it tells you and waits for your click. It checks each one itself: the announcement is signed by the author, with a key kept off GitHub, and the installer's fingerprint must match.

If .NET 10, the free Microsoft engine Hygie needs, is missing, the installer adds it through winget. Hygie is uninstalled from "Installed apps" in Windows.

## Why trust it

- **Everything can be read.** The code is open, and relies only on Microsoft libraries.
- **Everything is tested.** More than a thousand tests at each change. Then Hygie is installed, cleans, backs up, restores and is uninstalled for real, on a Windows that GitHub throws away afterwards.
- **Its rules are written down.** What it may delete, who it talks to, what it cannot do: [SECURITY.md](SECURITY.md), in French.

Hygie is young, and written by one person. Keep a backup, with it or without it.

## Take part

A problem, an idea, a clumsy English sentence: [open an issue](https://github.com/Oceryon/Hygie-Keeper/issues), in English or French. The translations are all in [`en.json`](src/Hygie.Coeur/Langues/en.json). Report a security flaw [in private](https://github.com/Oceryon/Hygie-Keeper/security/advisories/new).

Free software under the GNU General Public License, version 3 or later: [LICENSE](LICENSE).
