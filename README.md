# DICOM Migrator

A Windows program that moves large DICOM archives to a new PACS. It scans the files, puts clinic names in order, corrects tags, sends everything and checks that it arrived. Made for archives with millions of files.

![Scan](docs/scan.png)

> **First version.** It is tested with invented files and test servers, not yet against a commercial PACS. Begin with a small number of studies, check them in the PACS, and keep the originals until you are sure.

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
| **Scan** | Finds all DICOM files, also without extension, and shows what is broken. A new scan only reads new and changed files. |
| **Clinics** | Links different spellings of the same clinic. Can be skipped. |
| **Change tags** | Corrects tags in copies, or in the originals after they have been saved. Begins with a test run. |
| **Send** | Sends to one PACS with one or several servers. Checks everything first, shares the load, goes on when a server stops and continues where it was. Can send only at certain hours. |
| **Verify** | Asks the PACS which images it has of every study, and makes a report. |
| **Files** | Problem files, repair, unpack archives, view and edit tags, sort into folders, convert to JPG, PNG or MP4, delete large folders fast. |
| **PACS** | Finds out why a PACS does not answer. Clones a whole PACS to another PACS or folder, a part at a time. |
| **Several computers** | Lets more computers help with the sending. They find each other through a shared folder. |
| **Export** | Tags, studies, clinic names and problems to Excel, CSV or JSON. |

## Safe with your files

At the first start you choose what the program may do:

- **Read-only** never changes anything.
- **Hybrid** (recommended) changes copies in a work folder. The DICOM folder is only read.
- **Full access** can also change the originals. Each original is saved first.

An image counts as sent only when the PACS has confirmed it. A corrected image that the PACS says it already has does not count as sent, because the PACS may have the old version. Remove the old image in the PACS and send again.

Settings, log and status are kept in `%LOCALAPPDATA%\DICOM-Migrator`.

## Good to know before you delete anything

- **Verify compares image IDs, not the content.** If a PACS says that it saved an image but did not, or kept an older version without telling, the program cannot see it. Open some studies in the PACS.
- **Tags inside lists of tags (sequences) are not changed.**
- **Text that is part of the picture itself**, such as a name, is not removed.
- **Several computers** share only the sending. Scanning and corrections are done on the main computer. It is meant for large jobs. Small ones can take longer than with one computer.
- **Cloning** never removes anything in the new place, and lists what could not be cloned. If the old PACS limits its answers there can be studies it does not tell about, and the clone then never says that it is done. Do not change the address of a PACS or swap a disk in the middle of a clone.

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
