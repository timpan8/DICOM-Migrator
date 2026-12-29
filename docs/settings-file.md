# Settings from a file

Many computers can get their settings from one file. The program reads it at every start. It can be on a disk, in a shared folder or at a web address.

## Turn it on

**Settings, Program, Get the settings from.** Choose a file or shared folder, or a web address, and write where it is. A folder means the file `DICOM-Migrator-settings.json` in it.

Or choose it for one run only. This goes before the choice in the window:

```powershell
powershell -ExecutionPolicy Bypass -File .\DICOM-Migrator.ps1 -Settings \\server.example.net\settings
powershell -ExecutionPolicy Bypass -File .\DICOM-Migrator.ps1 -Settings https://settings.example.net/DICOM-Migrator-settings.json
```

## Make the file

Set up one computer. Then either

- choose a folder without a file, and press **Save to the file...**, or
- use **Back up settings, Export**, and put that file in the folder or at the web address.

It is the same file as an export. A part that is not in the file is left alone.

## What happens at a start

- The window opens at once and the file is read in the background. After 8 seconds without an answer the settings from the last time are used, and the program says so.
- What is changed only in the file is used. What is changed only on the computer stays, and is marked **Changed here**. When both have changed, the program shows what differs and asks.
- A new PACS address, port, AE title, certificate or changed link to a clinic is shown, old and new, with addresses and AE titles first. Nothing is sent before somebody has said yes. Other folders, where updates come from and a shorter log also need a yes.
- Nothing is changed while a job runs.
- What was there before is kept under **Back up settings, Earlier settings**.
- In Read-only nothing from the file is saved on the computer.

## Example

Every line can be left out. The names are invented.

```json
{
    "app": "DICOM Migrator",
    "format": 2,

    "aelist": [
        { "a": "MIGRATOR", "d": "This program" },
        { "a": "NEW_PACS", "d": "The new PACS" },
        { "a": "KLINIK01", "d": "North" }
    ],

    "links": [
        { "n": "North Animal Clinic", "c": "North" },
        { "n": "north animal clin.", "c": "North" }
    ],
    "off": [],
    "one": false,
    "clinicTag": true,

    "used": "New PACS",
    "servers": [
        {
            "name": "New PACS",
            "ae": "MIGRATOR",
            "rae": "NEW_PACS",
            "tls": false,
            "thumb": "",
            "share": 0,
            "nodes": [
                { "host": "pacs1.example.net", "port": 104, "share": 50, "ps": "", "gb": "" },
                { "host": "pacs2.example.net", "port": 104, "share": 50, "ps": "", "gb": 200 }
            ],
            "aes": [ "North\tKLINIK01" ]
        }
    ],

    "levels": [ "Clinic", "Patient ID", "Study date", "" ],

    "files": 0,
    "conn": 0,
    "low": false,
    "timeout": 60,
    "retries": 3,
    "full": false,
    "hours": true,
    "hourFrom": "18:00",
    "hourTo": "06:00",
    "hourWeek": true,

    "logkeep": 12,

    "upd": "\\\\server.example.net\\programs",
    "updauto": true
}
```

| Name | Meaning |
|---|---|
| `aelist` | AE titles (`a`) with a text (`d`) |
| `links` | A name in the files (`n`) and the clinic it belongs to (`c`) |
| `off` | Names that get no suggestions |
| `one` | `true`: clinics are skipped, and all images are sent to the AE title of the PACS |
| `clinicTag` | The clinic name is also written in the images |
| `used` | The PACS that is used, when there are more than one |
| `servers` | `ae`: this program. `rae`: the PACS. `tls`, `thumb`: encryption and the certificate of the PACS |
| `share` in a server | How the load is split: 0 automatic, 1 the same amount to all, 2 by weight, 3 only the first, the others are reserves |
| `nodes` | The addresses of one PACS. `share`: weight. `ps`: most images per second. `gb`: most GB per day |
| `aes` in a server | The clinic, `\t` and its AE title |
| `levels` | Folders when files are sorted, at most four |
| `files`, `conn` | Files and connections at the same time. 0 = automatic |
| `timeout`, `retries` | Seconds to wait for the PACS, 5 to 600. New tries, 0 to 20 |
| `full` | `true`: a scan reads whole files |
| `hours`, `hourFrom`, `hourTo`, `hourWeek` | Send only at these hours. `hourWeek`: all day on weekends |
| `logkeep` | Months the log is kept: 1, 3 or 12. 0 = always |
| `upd`, `updauto` | Where new versions are, and whether to look for them at the start |

The file can also have `mode` (`read`, `hybrid` or `open`) and folders such as `dicom` and `work`. They belong to one computer, so they are normally left out. A file can never give more access than the computer already has. On a new computer the most it can give is Edit copies only.

In JSON a `\` is written `\\`.

## Put it in a shared folder

Give everybody the right to read, and only those who look after the settings the right to write. The one who can write can suggest another PACS to all the others, although each of them has to say yes. The program notices if somebody else has saved since it read the file, and then saves nothing.

## Put it at a web address

Any web server that gives the file as it is works.

- Only **https**, with TLS 1.2 or newer and a certificate that Windows trusts for that name. There is no way around this in the program. With a certificate of your own, IT adds its issuer to the computers.
- `http` is accepted only for `localhost` and `127.0.0.1`.
- The address must not need a sign-in, and must not have a name or password in it. Let only your own network reach it.
- It may lead on to another https address, at most five times.
- The program cannot write to a web address. Press **Save as file...** and put the file there by hand.

## Safety

- The file is only read as data. Nothing in it is run.
- It can be at most 8 MB. Every value is checked. A wrong value is left out and written in the log, and the others are used. A list with something wrong in it is left out whole.
- Names the program does not know are left alone, and stay in the file when it is saved from the program.
- **Never write a password in the file.** The program never does, and it does not read one.
- Changes of tags can have patient data in their lists. They are left out unless you tick them.
