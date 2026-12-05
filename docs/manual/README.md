# RizzServer manuals

The *Installation and Configuration Manual* is written in Markdown, one file per chapter in `content/`, and built into a
self-contained HTML file and a PDF in the RizzDaddy Solutions manual style (the same layout as the RizzSCADA manuals:
cover, edition page, contents with page numbers, parts, numbered chapters and sections, running headers).

```bash
dotnet run docs/manual/build-manual.cs                         # HTML into artifacts/manual/
dotnet run docs/manual/build-manual.cs -- --pdf                # HTML and PDF (needs Chrome, Chromium or Edge; RIZZ_CHROME picks one)
dotnet run docs/manual/build-manual.cs -- --pdf --publish      # also refresh docs/RizzServer-Installation-and-Configuration-Manual.pdf
```

The builder is a .NET 10 file-based C# program (Markdig for Markdown, the Chrome DevTools protocol and the vendored
Paged.js for the PDF). It fails on a link to a chapter that is not in the book, a `#heading` a chapter does not have,
or a missing picture.

## Writing chapters

- `manual.json` lists the parts and chapters in order; a chapter is its file name in `content/` without `.md`.
- Link to another chapter by its file (`[Linux](linux.md#remove)`); heading ids are GitHub's, so the same links work
  when the chapters are read on GitHub. Links to other repository files go to GitHub in the built manual.
- Callouts: `> [!NOTE]`, `> [!TIP]`, `> [!WARNING]`, `> [!IMPORTANT]`, `> [!CAUTION]` on the first line of a quote.
- Placeholders: `{{version}}` (from `Directory.Build.props`), `{{year}}`, `{{date}}`, `{{product}}`.
- When a feature that changes installation or configuration lands, update the chapter and run the build with
  `--pdf --publish` in the same pull request.

## Third-party files

`vendor/paged.polyfill.min.js` is [Paged.js](https://pagedjs.org) (MIT, `vendor/pagedjs-LICENSE.md`); `vendor/fonts/`
holds the Inter typeface (SIL Open Font License, `vendor/fonts/Inter-OFL.txt`). Both are embedded into the built files.
