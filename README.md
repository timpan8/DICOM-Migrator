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
| **Verify** | Asks the PACS which images it has of every study, and makes a report. |
| **Problem files** | Broken files, duplicates, files that are not DICOM, and different images with the same ID, side by side. Choose one, some or all. |
| **Repair files** | Damaged headers and tags, missing IDs and images that are cut off. The originals are kept and every result is checked. |
| **Sort into folders** | Any tags as folder levels and file names, with ready profiles, an example and a test run. |
| **More tools** | Unpack archives, view and edit tags, convert to JPG, PNG or MP4, delete large folders fast. |
| **PACS** | Finds out why a PACS does not answer. Clones a whole PACS to another PACS or folder, a part at a time. A clone takes everything, also clinics that are left out under Send. |
| **Several computers** | Lets more computers help with the sending. They find each other through a shared folder. |
| **Storage** | Under Settings, and off until you choose it. Saves the list of files, what is sent, settings and tags in a file on this computer or in SQL Server. With SQL Server another computer can go on without scanning. A slow or missing server does not slow the sending down, but the sending stops when another computer has the archive or has changed something in it. |
| **Export** | Tags, studies, clinic names and problems to Excel, CSV or JSON. |

## Safe with your files

At the first start you choose what the program may do:

- **Read-only** never changes anything.
- **Hybrid** (recommended) changes copies in a work folder. The DICOM folder is only read.
- **Full access** can also change the originals. Each original is saved first.

An image counts as sent only when the PACS has confirmed it. A corrected image that the PACS says it already has does not count as sent, because the PACS may have the old version. Remove the old image in the PACS and send again.

Settings, log and status are kept in `%LOCALAPPDATA%\DICOM-Migrator`. Many computers can also get their settings from [one file](docs/settings-file.md), in a shared folder or at an https address.

## Good to know before you delete anything

- **Verify compares image IDs, not the content.** If a PACS says that it saved an image but did not, or kept an older version without telling, the program cannot see it. Open some studies in the PACS.
- **Rules do not change tags inside lists of tags (sequences).** Only Anonymise cleans them.
- **Anonymise is a help, not a guarantee.** Text that is part of the picture itself, such as a name, is not removed. Descriptions stay unless you tick them. Repair, View and edit tags, Unpack and pictures from another folder are not anonymised. Look at the images before you give them to anyone. [What is removed and what stays](docs/anonymise.md)
- **The database holds patient data.** Only one computer at a time sends from an archive, and a part of a clone belongs to one computer. Do not correct the same images on two computers. If you go on without a database that other computers have used, images can be sent twice or without their corrections.
- **Remove everything** also forgets the corrections. They must be made again before you send.
- **Several computers** share only the sending. Scanning and corrections are done on the main computer. It is meant for large jobs. Small ones can take longer than with one computer.
- **Cloning** never removes anything in the new place, and lists what could not be cloned. If the old PACS limits its answers there can be studies it does not tell about, and the clone then never says that it is done. Do not change the address of a PACS or swap a disk in the middle of a clone.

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
