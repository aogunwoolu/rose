# Rose

<picture><source media="(prefers-color-scheme: dark)" srcset="docs/readme/panel-dark.png"><img src="docs/readme/panel-light.png" alt="Rose's notes for a Word document" width="690"></picture>

Notes that turn up where you need them. A small number sits on the edge of the screen. Touch it to see the notes for the app, web page, file or folder you're in, and the ones you want everywhere.

- **Notes belong to places.** A page, a whole site, an Office file, a folder, an app, or everywhere.
- **They can wait.** Hide a note until this evening, Monday or next month, and it comes back by itself.
- **They clear themselves.** After a while, after you've opened them a few times, or when you leave. Cleared notes can be put back for 30 days.
- **They remember where they came from.** Drag in words, pictures or files, and one click goes back.
- **They do small jobs.** `rent 940 + bills 120` shows 1,060. "call Sam 3pm" reminds you.
- **They're text files** in a folder you choose, with earlier versions kept.

## Privacy

Rose asks the window in front what's open, the way a screen reader does. It writes that down only when you put a note there, and never looks inside private browser windows. A site's icon is fetched from that site the first time you add a note to it, never from an icon service. There's no account and nothing else is sent anywhere.

## Building

    dotnet build src/Rose
    dotnet test tests/Rose.Tests

`tests/Rose.Live` checks it against real apps with the real mouse. It waits until the PC is idle and stops if you touch it.
