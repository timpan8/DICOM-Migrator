# Anonymise: what is cleaned, what stays and why

Anonymise makes copies. The originals are never changed. The code is in `src/engine/8-Wash.cs` and `8-Tags.cs`, the tests in `tests/Anonymise.Tests.ps1` and `tests/AnonymiseMore.Tests.ps1`.

This is not the full profile of the DICOM standard (PS3.15, annex E), and the program does not claim that it is: it never writes `Patient Identity Removed` = YES. The comparison below with table E.1-1 was written from knowledge of the standard, not checked line by line against one edition of it. A tag that is missing here is still handled by the rules for unknown tags.

## How it is cleaned

- **Every depth.** A sequence that is kept is read item by item, and the same choices apply in it. This goes for sequences with and without lengths, private ones, and ones that are stored as unknown (UN) with implicit content.
- **Name, ID, birth date, referring vet, accession number and study ID** get a code, the year or an empty value at the top. Inside a sequence they are removed. If one of them is there twice, only the new value is written. If it has a type that cannot be read as text, it is removed, or the image is held.
- **Every value of type PN** is removed, whatever the tag is.
- **Free text in a tag that is on no list** is removed (LO, SH, ST, LT, UT, UC, UR, AE, and values of unknown type that can be read as text). So is most of what is in the groups 0010, 0012, 0032, 0038, 0040, 0070, 0088, 0400, 4008, curves (50xx) and overlays (60xx).
- **What was found is searched for.** The names, IDs and numbers that were taken away are looked for in the texts that are left. A text that has one of them is removed too, for example a description with the name of the patient. This goes for harmless tags as well, also in files without types. An image with more than 5,000 different names and words to look for is held.
- **The head of the file** (the first 128 bytes, and everything in group 0002 that is not needed to read the file) is written again without them. Groups below 0008 in the data itself are removed.
- **What cannot be read** is removed whole. If the image needs it to be shown right (groups 0022, 0028, 0048, 0054 and 5200, and a few more), or if there are more tags after the image, the image is held. It is not sent, and the log says why.
- Reports, documents and other files that are not pictures are not anonymised and not sent.

## Nothing is sent before the copies are saved

From the tick until the copies are saved, Send, the trial round, other computers, Back up PACS and Follow hold every image. After that they only take copies with the mark of the same choices (0012,0063). It is kept with the list of the archive (`anonymise.txt`), so it is the same after a restart and for files of a later scan. If that file cannot be read, everything is held.

## Copies from an older version

Version 0.10.0 could leave a name in a few kinds of unusual files: texts in files without types, the first tags when they were there twice or had the wrong type, names in 0009,1001 when private tags were kept, and files with more than 400 names. This version removes more, so the mark in 0012,0063 has a new number (`3-`). Copies with the old mark are not sent. This is only true for copies that the program knows as copies. If the Copies folder is opened as a DICOM folder of its own, or its files are put in a folder that Auto send watches, they count as originals and are sent. The program says that they were made by an older version, and holds everything until they are saved again under Change tags. If the corrections are forgotten, the sender still finds the old mark in each copy and holds it. The way on is to save the copies again with Anonymise on, or to remove them. The patients keep their codes, but not after the corrections are forgotten. Images that were sent before are not taken back, so look at them in the PACS.

When more is cleaned the next time, change both numbers in `Anon` in `8-Tags.cs`.

## Attributes of table E.1-1 that are left

| What | Tags, for example | Why |
|---|---|---|
| UIDs of study, series, image, frame of reference, and references to them | 0008,0018 0020,000D 0020,000E 0020,0052 0008,1155 | The images must stay together, and Send and Verify sent images know an image by them. Whoever has the originals can match them. |
| Dates and times of study, series and image | 0008,0020-0033 0018,1012 | Needed to compare studies over time. Only the birth date is cut to the year. |
| Sex, neutered, age, size, weight | 0010,0040 0010,2203 0010,1010 0010,1020 0010,1030 | Needed to judge the image and the dose. |
| Species and breed | 0010,2201 0010,2202 0010,2292 | Needed to judge the image. A rare breed can point at one animal. |
| Maker, model and software of the machine | 0008,0070 0008,1090 0018,1020 | Needed to show and measure the image. The serial number, the station and the detector ID are removed with "Clinic and department". |
| Contrast, tracer and other texts about the method | 0018,0031 0018,1040 0054,1105 | Part of how the image was made. |
| Time zone | 0008,0201 | Belongs to the times. |
| The picture | 7FE0,0010 | Text that is burned in, and comments inside compressed pictures, are **not** found. Look at the pictures. |

Only when they are not ticked:

| Choice | What stays | Good to know |
|---|---|---|
| Descriptions (not ticked from the start) | 0008,1030 0008,103E 0018,1030 0032,1060 0040,0254 and more | The description often says what kind of image it is. A description with the name or ID of the patient is removed anyway. Another name in it stays. |
| Private tags | Odd groups | PN values and texts with a known name are removed anyway. Values that are packed in the maker's own way are searched for the names, but cannot be understood. |
| Any other choice | Its tags, at every depth | The user has chosen it. |

## Other limits

- A file without types (implicit) does not say which unknown tags are names. There, all readable text in unknown tags is removed.
- A readable text in an unknown tag that says it is binary (OB, OW) is only removed when it has a name that was found.
- A short word (one or two letters) is only recognised when it is the whole text. Names in Chinese, Japanese and Korean often have two letters, so there a name inside a longer text in a harmless tag can stay.
- A name that is spelled in another way than in the name tags is only found in tags that are removed anyway.
- Numbers, dates and codes (CS) in unknown tags are kept if they are not one of the values that were found.
- The names of files and folders are not changed.
- Rules, Replace from a list and clinic names work on the top level only.
