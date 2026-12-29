# DICOMweb: how it should work

A plan for the function under [Ideas for later](ideas.md). Nothing is built yet. The goal is a backup that is right with every server, also with those that do not follow the standard in everything.

The rule for all of it: **never trust that the server did what it was asked. Check the answer.**

## Find out what the server can do

A button, Test connection, asks a few small questions and remembers the answers for that server. They are asked again when the address is changed.

| What can differ | How the program handles it |
|---|---|
| A search field is ignored without an error, and everything comes back | Ask with a value that cannot exist. If rows come back, the field is not used in questions. Every row is also checked against the search in the program |
| `offset` is ignored, so page 2 is page 1 again | Compare the first study in both pages. If it is the same, the list is divided by date instead |
| The answer has a highest number of rows, also when more is asked for | A full answer is never taken as the whole list. Look for the `Warning` header, and divide the question |
| No sorting, or another order than expected | The program sorts by itself |
| Unknown parameters give error 400 | Only parameters that have worked are used |
| `includefield` with a list is refused | Try a list, then `all`, then nothing |
| Lists for all series or images at once are refused | Ask one study at a time |
| `/metadata`, `/rendered` or `/thumbnail` is missing | Not needed. Only the search and the original files are used |
| AE titles in the address are case-sensitive | Kept exactly as written |
| Wildcards work in different ways | Tested for each field. `*` at the end is the most common |

## List everything without losing any

- Divide by study date, newest first. Make the period shorter when the answer is full or slow, and longer when it is almost empty.
- A search without any limit can be very slow, also with `limit=1`. The program always asks for a period.
- Compare with the number the server gives, when it gives one.
- Studies without a date are not found by date. Look for them by the beginning of the patient ID, where there are more studies than studies with a date.
- Dates in the future or long ago are wrong but real, and are included.
- A study with more images than fit in one answer is divided by series and image number.
- What cannot be listed is told with a number. Then the backup is not called complete.

## Download

- One image at a time (WADO-RS), many at the same time. Each question can take seconds, so the number at the same time decides the speed.
- Read the multipart answer tolerantly: line breaks before the first part, boundaries with and without quotation marks, and a boundary in the header that is written in another way than in the body. An answer that is cut off is an error, never a short image.
- Ask for the original (`transfer-syntax=*`). The header can say the wrong transfer syntax, so the one in the file itself is used.
- Try again after a break, wait longer each time, and respect `Retry-After`. The connection can be away for a while in a long backup.
- Write to a temporary name, flush, and then rename. A half file never has the right name.
- Stop when the disk is almost full, before it is.

## Check

- The file is whole, and has the image ID and study ID that were asked for.
- The size is compared only if the server gives a size that is right for the first images. It can be in an unusual tag or unit.
- A list with size and SHA-256 for each file is written last, when the whole study is there. A study with that list is complete, and is skipped the next time.
- An image that the server has damaged is kept as it is, with a note.

## Several AE titles

- Every AE title has its own queue and its own folder. The workers take from the queues in turn, so a large archive does not hold up a small one.
- The speed is for all of them together, since they are often on the same server.
- After many failures in a row an AE title is given up and named in the result. The others go on.
- The same study on two AE titles is kept in both.

## Safety

- https is used when the server has it. With http the program says that images and names go unprotected over the network.
- Passwords and keys are stored protected for the Windows user, never in the settings file or a log.
- The program does not follow a redirect to another server with the sign-in.
- Addresses and AE titles are never put in the program or in the examples.

## Tests

A small test server in the tests can behave in each of the ways in the table above, so that every one is tested without a real PACS. At least one freely available DICOMweb server is tested too, as an example of one that follows the standard.
