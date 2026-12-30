# Ideas for later

Ideas that are written down so they are not forgotten. Nothing is being built yet. What is marked **Planned** is meant for the version after 0.11.0, and the rest is not decided. Some of it may become a separate, more advanced program, so that this one stays simple.

Do you want to build one of them? Open an [issue](https://github.com/timpan8/DICOM-Migrator/issues) first, so that two people do not do the same work.

## 1. Archive view

A page that works like the list in a PACS, over everything that has been scanned. It is a view of the data and not an image viewer.

- One table with patients, studies, series and images, with fast search, filters and sorting on any column.
- Right-click one or several rows: send, save to a folder, show tags, export the list.
- Must stay fast with millions of images. The list of files and the built-in database can be the base.
- Everything that is held or corrected in the rest of the program must be respected here too.

First step: only what has been scanned. Second step: choose a PACS in the same page, search directly in it and download from it. The same table, search and right-click are used for both, and it is always clear which one is shown.

Open question: should images that are already sent be shown with where they are?

## 2. Receive images like a small PACS

**Planned for the version after 0.11.0.** More may be added to that version before the work begins. It is tried out in a clickable prototype first.

Turn on a simple receiver, so that a modality or another PACS can send images directly to this computer.

- Settings: AE title, port, and which senders are allowed.
- Choose what happens with the images: save in a folder, sort into folders by tags, or send on. Rules decide, for example by sender, type of image or clinic.
- It only receives. Others cannot search in it or fetch images from it, so it does not replace a PACS.
- An image is confirmed to the sender only when it is safely on the disk. When the disk is almost full, it says no instead of losing images.
- Can start with Windows, because a receiver that is not running gets nothing.
- Parts exist: cloning can already receive images, and there are ready functions for sorting into folders.

Open question: some modalities also want a worklist or a receipt (storage commitment). Is that needed?

## 3. DICOMweb

**Planned for the version after 0.11.0.** It is tried out in the prototype first.

Fetch and back up images from a PACS over DICOMweb, in the same way as from an ordinary PACS. It is for backup and moving, not for looking at images.

- Search and filter studies in the service, choose some or everything that matches, and download them to a folder. The rest of the program then works with them as with any other files.
- Back up everything: newest first, can be stopped at any time and goes on where it was.
- Several AE titles or addresses at the same time. The program takes turns between them, and one that does not work does not stop the others.
- Choose the speed: how many images at a time and at most how many MB per second. It can be changed while the download runs.
- A study is called complete only when every image the server says it has is on the disk and checked.
- Works with any DICOMweb server, also those that do not follow the standard in everything. The program finds out what the server can do and adapts.
- Later perhaps: upload (STOW-RS).

How it should work with servers that differ is in [DICOMweb: how it should work](dicomweb.md).

Open questions: which ways to sign in are needed first (none, user name and password, key), and does the service allow a download of the whole archive?
## 4. Alerts

**Perhaps in the version after 0.11.0.** It is tried out in the prototype first, and is built only if it turns out good and simple.

A short message, for example to Microsoft Teams, when a long job is done, has stopped or needs an answer. Off from the start, and never with patient data.

## 5. Several computers, easier to handle

**Planned for the version after 0.11.0.** It is tried out in the prototype first.

- A box in the menu, "Sending from", that always shows which computers are active.
- Click it for a list where each computer is ticked on or off, with its state: sends, ready, needs attention or no contact. A computer that is ticked off finishes what it is doing, and the others take the rest.
- A page, "Remote connections", where computers are added and removed. It says why a computer does not work, for example that it does not reach the DICOM folder.

Open question: should the program also be able to start itself on another computer? That needs sign-in and administrator rights there.

Safety: when an image is held, or Anonymise is switched on, while other computers help, they hear it through the shared folder, normally within a second. Images can leave in that time. The goal is that a helping computer asks before every image, without slower sending.

## 6. Tidier code

**Planned for the version after 0.11.0, before the new functions.** The program looks and works the same afterwards. It is still one file to download, with nothing to install.

1. One statement on each line. Many lines hold several today, which makes the code hard to read and changes hard to follow.
2. One file for each page, with its look beside its code. Today all pages share one XAML file.
3. One common check of what may be sent. Send, Auto send, PACS to PACS and the clone all go through it, and so must everything new.
4. Quick tests for every change, also on GitHub. The long ones are run before a release.
5. A short guide for developers: where things are, how to build and test, and the rules that must never be broken, such as that the originals are not changed.

One part at a time, with all tests in between and no new functions at the same time.

## 7. Your own settings at the top of the program file

**Planned for the version after 0.11.0.**

- A short and clear part at the very top of `DICOM-Migrator.ps1`, for what is often the same everywhere: PACS with address, port and AE titles, the own AE title, clinic names with their other spellings, folders, access and speed.
- Easy to edit in Notepad, with an example for each line. Empty means that the program works as usual.
- A mistake in it is told in plain words with the line, and the program starts anyway.
- A button that saves the present settings into a copy of the program file, so that nobody has to write it by hand.
- An update keeps the part.
- Never passwords. Do not publish a file with your own addresses and names in it.

A small helper, `Edit-Settings.ps1`, fills it in. It is a file of its own that works without the program running:

- Point out `DICOM-Migrator.ps1`. The helper shows what is in it now.
- Paste lists from Excel, a mail or a text file: clinic names with their other spellings, PACS and AE titles. One on each line, or in columns.
- It shows what it understood, and what is wrong or there twice, before anything is saved.
- It saves the old program file as a copy first, changes only the part at the top, and checks that the program file still works.
- It can also copy the settings from an older program file to a new one.
- Same demands as the program: ordinary user, Windows PowerShell 5.1, nothing to install.

It is an addition to the [settings file](settings-file.md), which is better when many computers get their settings from one place.

Decided: at the first start the values are written to the local settings, and the program works from those afterwards. Changes in the program are kept.

When the part at the top has got new values and the program has been started on the computer before, it asks once: add them, keep mine, or show what differs. It asks again only when the part is changed the next time.

## 8. Where the program keeps its files, easier to find

**Planned for the version after 0.11.0.**

- The list of places moves from Settings, Program, where it is folded in, to Settings, Folders.
- It shows how large each place is.
- It says which ones hold patient data, and that the folder with settings and status must not be deleted in the middle of a job.
- That folder can be moved to another disk from the window. Today it needs the parameter `-DataDir`. Everything is copied and checked before the old one is removed.

## 9. Install for everyone on the computer

**Planned for the version after 0.11.0.**

- A choice at the installation: only for me, as today, or for everyone on this computer.
- For everyone: the program is put in Program Files, and settings and status in one common folder, `C:\ProgramData\DICOM-Migrator`. An administrator is needed once, at the installation.
- All accounts then work with the same settings, and know what is already sent, corrected and held.
- One at a time. If somebody else has the program open, it says who.
- Everyone who can sign in to the computer can use it. There is no list of who may. The common folder holds patient data, and the installation says so.
- Settings and status that an account has already can be taken along.
- Shared settings is the default. It can be turned off for all at the installation, and each person can turn it off under Settings, Program. The shared settings are then copied to that person's own folder, `%LOCALAPPDATA%\DICOM-Migrator`, and changes there are only theirs. The shared ones are left as they are for the others. It can be turned on again.
- Decided: what is sent, corrected and held is always shared, and that cannot be turned off. Otherwise two persons could send the same images twice, or send images that somebody else has held back.

## 10. No short stops in the window

**Planned for the version after 0.11.0.** A known limit in 0.10.0 and 0.11.0.

With very many files the window can stand still for a short moment, up to about a third of a second on a quiet computer. The goal is under 0.1 seconds in every step, in both versions of PowerShell.

- First find out why, one step at a time. The cause is not known yet.
- The test for it keeps its limit and fails until the goal is reached.
- Sending must not become slower.

## 11. Small gaps in 0.11

**Planned for the version after 0.11.0.**

- Anonymise in one DICOM folder, sending from another that has the same files: Send should warn at once, not only when the copies are saved.
- Copies that were anonymised with 0.10.0 and are opened as a DICOM folder of their own should be recognised and held.
- A second start while the first window is still opening should wait longer before it says that the program is already open.
- PACS to PACS can ask about several studies in one question, or on connections that are open already. Then it needs fewer connections.
- PACS to PACS and Auto send share the connections to a PACS. If a connection takes more than 3 seconds to open just as the turn ends, there can be one too many for a moment.
- A job that is running should use more connections at once when the limit is raised, not only after it is started again.
- Several computers: a helper is called "Ready" a little before it has tried the PACS and the folders. It gets no work until then.
- Several computers: the text beside a question can be a moment late.
- "Running" is shown while refused images are tried again. It should say that they are tried again.
- The check before sending says "No broken files" also when it has not read any file.
- The list of when nothing was sent can show a gap after the window has been busy for a couple of seconds.
- When the program closes, it should wait for the filling of the database that is going on.
