# DICOM Migrator

A Windows program that moves large DICOM archives to a new PACS. It scans the files, puts clinic names in order, corrects tags, sends everything and checks that it arrived. Made for archives with millions of files.

![Overview](docs/overview.png)

> **Early version.** It is tested with invented files and test servers, not yet against a commercial PACS. Begin with a small number of studies, check them in the PACS, and keep the originals until you are sure. Anonymise, Repair, the database and several computers are the newest parts, so look at a few studies in the PACS after you have used them.

## Start

1. Download **DICOM-Migrator.ps1**. That one file is the whole program.
2. Right-click it and choose **Run with PowerShell**.

It runs as an ordinary user in the Windows PowerShell 5.1 that is part of Windows 10 and 11. Nothing has to be installed. If Windows denies access to a folder, the program offers to restart as administrator.

If Windows stops the file because it was downloaded, run this in the folder where it is:

```powershell
powershell -ExecutionPolicy Bypass -File .\DICOM-Migrator.ps1
```

PowerShell 7 is not needed. If it is installed you can turn it on under **Settings**.

## What it does

| Page | |
|---|---|
| **Overview** | Shows the next step, how far each step has come and the status of every clinic. The search finds patients, clinics and dates. |
| **Scan** | Finds all DICOM files, also without extension, and shows what is broken. A new scan only reads new and changed files. |
| **Clinics** | Puts different spellings of the same clinic together, also when one name stands for several clinics. Keeps a list of saved names. Only the same name in another way of writing is ticked from the start, the rest are suggestions. Can be skipped. |
| **Change tags** | Corrects tags in copies, or in the originals after they have been saved: rules, replacing from a list, and anonymising. Begins with a test run. |
| **Send** | Sends to one PACS with one or several servers. Checks everything first, shares the load, goes on when a server stops and continues where it was. Can send only at certain hours. |
| **Verify sent images** | Asks the PACS which images it has of every study, and makes a report. |
| **Problem files** | Broken files, duplicates, files that are not DICOM, and different images with the same ID, side by side. Choose one, some or all. |
| **Repair files** | Damaged headers and tags, missing IDs and images that are cut off. The originals are kept and every result is checked. |
| **Sort into folders** | Any tags as folder levels and file names, with ready profiles, an example and a test run. |
| **More tools** | Unpack zipped studies, DICOM tag editor, DICOM to image/video (JPG, PNG or MP4), Delete large folders. |
| **PACS** | PACS connection test finds out why a PACS does not answer. Back up PACS copies a whole PACS to a folder, another disk or another PACS, a part at a time, and only reads the source. A backup takes everything, also clinics that are left out under Send. |
| **PACS to PACS** | Copies all or chosen studies from one PACS to another, or saves them as files. The old PACS is only asked. A study is done when the new PACS says that it has every image, and what could not be copied is listed with the reason. An image that the new PACS already has in another study is not noticed: what happens then is up to that PACS. |
| **Auto send** | Watches one or more folders and sends everything that is put there: DICOM with or without extension, folders and zip. What is sent is moved to Handled, and what cannot be sent to Problems, with the reason. |
| **Several computers** | Lets more computers help with the sending. They find each other through a shared folder. |
| **Index database** | Under Settings, and off until you choose it. Saves the list of files, what is sent, settings and tags in a file on this computer or in SQL Server. With SQL Server another computer can go on without scanning. A slow or missing server does not slow the sending down, but the sending stops when another computer has the archive or has changed something in it. |
| **Export** | Tags, studies, clinic names and problems to Excel, CSV or JSON. |

## Safe with your files

At the first start you choose what the program may do:

- **Read-only** never changes anything.
- **Edit copies only** (recommended) changes copies in a work folder. The DICOM folder is only read.
- **Full access** can also change the originals. Each original is saved first.

An image counts as sent only when the PACS has confirmed it. A corrected image that the PACS says it already has does not count as sent, because the PACS may have the old version. Remove the old image in the PACS and send again.

Settings, log and status are kept in `%LOCALAPPDATA%\DICOM-Migrator`. Many computers can also get their settings from [one file](docs/settings-file.md), in a shared folder or at an https address.

Under **Settings, Program** the program can start with Windows, and start again after a crash. Both are off from the start. The first one puts one icon in your own Startup folder, which Windows shows in its list of startup programs. Sending, Auto send, Back up PACS and PACS to PACS go on by themselves then. Work that changes files waits for you. Sending goes on only to the same PACS, from the same DICOM folder and with the same clinics as before. Ending the program in Task Manager counts as a crash.

## Good to know before you delete anything

- **Verify sent images compares image IDs, not the content.** If a PACS says that it saved an image but did not, or kept an older version without telling, the program cannot see it. Open some studies in the PACS.
- **Rules do not change tags inside lists of tags (sequences).** Only Anonymise cleans them.
- **Anonymise is a help, not a guarantee.** Text that is part of the picture itself, such as a name, is not removed. Descriptions stay unless you tick them. Repair files, DICOM tag editor, Unpack zipped studies and pictures from another folder are not anonymised. Anonymise applies to the DICOM folder where you switch it on. If the same files are also part of another DICOM folder and you send from that one, they go with the names in them, and Send does not warn until the copies are saved. Look at the images before you give them to anyone. [What is removed and what stays](docs/anonymise.md)
- **The database holds patient data.** Only one computer at a time sends from an archive, and a part of a backup belongs to one computer. Do not correct the same images on two computers. If you go on without a database that other computers have used, images can be sent twice or without their corrections.
- **Remove everything** also forgets the corrections. They must be made again before you send.
- **PACS to PACS straight between the servers** cannot be stopped image by image. If you switch Anonymise on or press Stop in the middle, the old PACS is asked to stop, but it decides itself what it still sends. Through this computer, every image is checked just before it is sent.
- **With very many files the window can stand still for a short moment.** With an invented list of 5,000,000 images the longest was 0.35 s in Windows PowerShell 5.1 and 0.23 s in PowerShell 7. Version 0.10.0 is about the same. The work goes on meanwhile.
- **Several computers** share only the sending. Scanning and corrections are done on the main computer. If you hold images or switch Anonymise on while they send, the other computers hear it through the shared folder, normally within a second. What they send before that has gone. If that matters, press Pause first and wait until it no longer says Pausing. Then nothing is on its way. A computer that loses the shared folder goes on for up to 20 seconds and then stops by itself. If the main computer loses the folder, the others finish the work they already have, which can take a minute or more. It is meant for large jobs. Small ones can take longer than with one computer.
- **Auto send** works while the program is open and someone is signed in. Give it a folder that is used for nothing else. It never sends what Send would hold or ask about: then the file waits, and the page says why. This includes what is held, corrected or anonymised in other DICOM folders that this computer knows. When the PACS says that it already has an image with the same ID, the image is fetched from the PACS and compared. Only the same content counts as handled; otherwise, or when the PACS does not let it be fetched, the file goes to Problems. A copy that was broken off but has its full size, with zeros at the end, looks like a whole image and cannot be told from one: copy to another name or folder first, then move it in. An image whose picture is nothing but zeros is sent too. A PACS that writes its images in another way than they came, for example with another compression, or that does not let images be fetched, can give many files under Problems although it has them.
- **Connections to each PACS server.** A number that you set is one limit for Auto send and PACS to PACS together, for each server. It includes very large images, the test of a PACS that was away, and the images that Auto send fetches to compare. PACS to PACS uses at most as many again, and never more than 14, that only ask the PACS what it has. If your PACS allows a certain number of connections, choose half of it. Send and Back up PACS count for themselves: if one of them works at the same time as Auto send to the same PACS, each can use the whole number. When PACS to PACS goes straight between the servers, the old PACS decides how many it uses.
- **The same image ID in another study.** An image ID should only be used once. If the new PACS already has another image with the same ID, in another study, and the PACS replaces images, the old one there is lost. The program asks about the study that it sends, so it does not see it. This is true for Send, Auto send, Back up PACS and PACS to PACS.
- **Back up PACS** sends no image to a PACS that is held, corrected or anonymised in another DICOM folder on this computer. It waits, and the list says why. A copy to a disk has everything. Back up PACS never removes anything in the new place, and lists what could not be copied. If the old PACS limits its answers there can be studies it does not tell about, and the backup then never says that it is done. Do not change the address of a PACS or swap a disk in the middle of a backup.

## Ideas for later

Nothing here is being built yet. Help is welcome. [Read more](docs/ideas.md)

- **Archive view:** a list like in a PACS over all scanned images, and later directly in a PACS, with search, filters and right-click to send, save or show tags.
- **Receive images** (planned for the version after 0.11.0): a modality can send directly to this computer, which saves the images or sends them on by rules.
- **DICOMweb** (planned for the version after 0.11.0): search in, download from and back up a PACS over the web, from several AE titles at the same time.
- **Several computers** (planned for the version after 0.11.0): see which computers are sending, and turn them on or off in a list.
- **Own settings at the top of the program file** (planned for the version after 0.11.0): PACS, AE titles and clinics that are always the same, with a small helper that fills them in from pasted lists.
- **Tidier code** (planned for the version after 0.11.0): easier to read, test and help with.
- **Where the files are** (planned for the version after 0.11.0): all places in one list under Settings, with size, and the settings folder can be moved.
- **Install for everyone on the computer** (planned for the version after 0.11.0): common settings and status for all accounts.
- **No short stops in the window** (planned for the version after 0.11.0): it can stand still for a moment with very many files.
- **Alerts** (perhaps in the version after 0.11.0): a message when a long job is done or needs an answer.

## For developers

The engine is C# 5 in `src/engine`, compiled at the first start by the compiler that is part of Windows. The window is WPF in `src/app`. This builds the single file:

```powershell
powershell -ExecutionPolicy Bypass -File build\Build.ps1
```

The tests use invented files and a small test PACS on this computer. Every file in `tests` that ends in `.Tests.ps1` can be run on its own, in Windows PowerShell 5.1 and in PowerShell 7:

```powershell
powershell -ExecutionPolicy Bypass -File tests\Engine.Tests.ps1 -Work C:\Temp\dm-test
powershell -Sta -ExecutionPolicy Bypass -File tests\Window.Tests.ps1 -Work C:\Temp\dm-window
powershell -ExecutionPolicy Bypass -File tests\Bench.ps1 -Work C:\Temp\dm-bench
```

There is also a [version for the web browser](https://timpan8.github.io/DICOM-Migrator-Web/). It scans and corrects files, but cannot send to a PACS yet.

This program is not a medical device.
