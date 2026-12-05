#!/usr/bin/env dotnet
#:package Markdig@1.6.0
#:property PublishAot=false
// Builds the RizzServer manuals (docs/manual) into one self-contained HTML file per book and, with --pdf, a PDF laid out
// by Chrome/Chromium/Edge with the vendored Paged.js (cover, contents with page numbers, running headers). The look is
// the RizzDaddy Solutions manual style shared with RizzSCADA.
//
//   dotnet run docs/manual/build-manual.cs                 # HTML only, into artifacts/manual/
//   dotnet run docs/manual/build-manual.cs -- --pdf        # HTML and PDF (RIZZ_CHROME chooses the browser)
//   dotnet run docs/manual/build-manual.cs -- --pdf --publish   # also copy the PDF to docs/
//
// The build fails on a link to a chapter that is not in the book, a #heading a chapter does not have, or a missing picture.

using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Markdig;

var here = ManualPaths.Here();
var repoRoot = Path.GetFullPath(Path.Combine(here, "..", ".."));
var wantPdf = args.Contains("--pdf");
var publish = args.Contains("--publish");
var outDir = Path.Combine(repoRoot, "artifacts", "manual");
Directory.CreateDirectory(outDir);

var conf = JsonNode.Parse(File.ReadAllText(Path.Combine(here, "manual.json")))!.AsObject();
var version = Regex.Match(File.ReadAllText(Path.Combine(repoRoot, "Directory.Build.props")), "<Version>([^<]+)</Version>").Groups[1].Value;
var today = DateTime.UtcNow;
var dateText = today.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
var errors = new List<string>();

string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
string StripTags(string html) => Regex.Replace(Regex.Replace(html, "<[^>]+>", " "), @"\s+", " ")
    .Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&#39;", "'").Replace("&amp;", "&").Trim();
string Placeholders(string s) => s.Replace("{{version}}", version).Replace("{{year}}", today.Year.ToString()).Replace("{{date}}", dateText)
    .Replace("{{product}}", (string)conf["product"]!);
static string Roman(int n) => n is >= 1 and <= 12 ? new[] { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII" }[n] : n.ToString();
static string Letter(int n) => ((char)('A' + n - 1)).ToString();

// GitHub's heading ids, so links written for GitHub's Markdown view work in the manual too.
Func<string, string> Slugger()
{
    var seen = new Dictionary<string, int>();
    return text =>
    {
        var b = Regex.Replace(text.ToLowerInvariant().Trim(), @"[^\p{L}\p{N}\s_-]", "");
        b = Regex.Replace(b, @"\s", "-");
        seen[b] = seen.TryGetValue(b, out var n) ? n + 1 : 1;
        return n == 0 ? b : $"{b}-{n}";
    };
}

var pipeline = new MarkdownPipelineBuilder().UsePipeTables().UseTaskLists().UseAutoLinks().UseEmphasisExtras().UseGenericAttributes().Build();
string DataUri(string file, string mime) => $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(file))}";

foreach (var bookNode in conf["books"]!.AsArray())
{
    var book = bookNode!.AsObject();
    var bookId = (string)book["id"]!;
    var bookTitle = (string)book["title"]!;
    var fullTitle = $"{conf["product"]} {bookTitle}";

    // ---- chapters: key = file name without extension; headings collected first so cross-references can be checked
    var items = book["contents"]!.AsArray();
    var chapterFiles = items.Where(i => i is JsonValue).Select(i => (string)i!).ToList();
    var chapterKeys = chapterFiles.ToDictionary(f => Path.GetFullPath(Path.Combine(here, "content", f + ".md")), f => Path.GetFileName(f));
    var headingIds = new Dictionary<string, HashSet<string>>();
    foreach (var (file, _) in chapterKeys)
    {
        if (!File.Exists(file)) { errors.Add($"{bookId}: chapter {file} does not exist"); continue; }
        var slug = Slugger();
        headingIds[file] = Regex.Matches(File.ReadAllText(file), @"^#{2,6}\s+(.+?)\s*$", RegexOptions.Multiline)
            .Select(m => slug(StripTags(Markdown.ToHtml("## " + m.Groups[1].Value, pipeline)))).ToHashSet();
    }

    var toc = new List<TocEntry>();
    var body = new StringBuilder();
    int part = 0, chapter = 0, appendix = 0;
    var inAppendices = false;
    foreach (var item in items)
    {
        if (item is JsonObject o)
        {
            if (o["part"] is { } p)
            {
                part++;
                var id = $"part-{part}";
                toc.Add(new TocEntry("part", id, (string)p!, $"Part {Roman(part)}", []));
                body.Append($"<section class=\"part\" id=\"{id}\"><div class=\"part-label\">Part {Roman(part)}</div><h1 class=\"part-title\">{Esc((string)p!)}</h1>");
                if (o["intro"] is { } intro) body.Append($"<p class=\"part-intro\">{Esc(Placeholders((string)intro!))}</p>");
                body.Append("</section>\n");
            }
            if (o["appendices"] is not null)
            {
                inAppendices = true;
                toc.Add(new TocEntry("part", "appendices", "Appendices", "", []));
                body.Append("<section class=\"part\" id=\"appendices\"><div class=\"part-label\">&nbsp;</div><h1 class=\"part-title\">Appendices</h1></section>\n");
            }
            continue;
        }

        var file = Path.GetFullPath(Path.Combine(here, "content", (string)item! + ".md"));
        if (!File.Exists(file)) continue;
        var key = chapterKeys[file];
        var (prefix, label) = inAppendices ? ("Appendix", Letter(++appendix)) : ("Chapter", (++chapter).ToString());
        var where = Path.GetRelativePath(repoRoot, file);
        var html = Markdown.ToHtml(Placeholders(File.ReadAllText(file)), pipeline);

        // headings: chapter title, numbered sections, ids prefixed with the chapter key
        var slug = Slugger();
        var sections = new List<TocEntry>();
        string? title = null;
        var h2 = 0;
        html = Regex.Replace(html, @"<h([1-6])(?: id=""[^""]*"")?>(.*?)</h\1>", m =>
        {
            var depth = int.Parse(m.Groups[1].Value);
            var inner = m.Groups[2].Value;
            var text = StripTags(inner);
            if (depth == 1)
            {
                title = text;
                return $"<h1 class=\"chapter-title\" id=\"{key}\"><span class=\"num\">{prefix} {label}</span><span class=\"sep\"> · </span><span class=\"t\">{inner}</span></h1>";
            }
            var id = $"{key}--{slug(text)}";
            var n = depth == 2 ? $"{label}.{++h2}" : "";
            if (depth == 2) sections.Add(new TocEntry("section", id, text, n, []));
            return $"<h{depth} id=\"{id}\">{(n.Length > 0 ? $"<span class=\"num\">{n}</span> " : "")}{inner}</h{depth}>";
        }, RegexOptions.Singleline);
        if (title is null) errors.Add($"{where}: has no # title");

        // links: chapters of the book become in-book references; other repository files go to GitHub
        html = Regex.Replace(html, @"<a href=""([^""]*)""", m =>
        {
            var href = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
            if (Regex.IsMatch(href, "^(https?:|mailto:)", RegexOptions.IgnoreCase)) return $"<a target=\"_blank\" rel=\"noopener\" href=\"{Esc(href)}\"";
            string target;
            if (href.StartsWith('#'))
            {
                if (href.Length > 1 && !headingIds[file].Contains(href[1..])) errors.Add($"{where}: link to {href}, but the chapter has no such heading");
                target = href.Length > 1 ? $"#{key}--{href[1..]}" : $"#{key}";
                return $"<a class=\"xref\" href=\"{Esc(target)}\"";
            }
            var parts = href.Split('#', 2);
            var abs = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, Uri.UnescapeDataString(parts[0])));
            var anchor = parts.Length > 1 ? parts[1] : "";
            if (chapterKeys.TryGetValue(abs, out var otherKey))
            {
                if (anchor.Length > 0 && !headingIds[abs].Contains(anchor)) errors.Add($"{where}: link to {href}, but that chapter has no heading #{anchor}");
                return $"<a class=\"xref\" href=\"#{otherKey}{(anchor.Length > 0 ? "--" + anchor : "")}\"";
            }
            if (!File.Exists(abs) && !Directory.Exists(abs)) { errors.Add($"{where}: link to {href}, which does not exist"); return "<a href=\"#\""; }
            var url = $"{conf["repoUrl"]}/blob/main/{Path.GetRelativePath(repoRoot, abs).Replace('\\', '/')}{(anchor.Length > 0 ? "#" + anchor : "")}";
            return $"<a target=\"_blank\" rel=\"noopener\" href=\"{Esc(url)}\"";
        });

        // pictures: embedded, numbered, captioned
        var figure = 0;
        html = Regex.Replace(html, @"<p><img src=""([^""]+)"" alt=""([^""]*)""(?: title=""([^""]*)"")? /></p>", m =>
        {
            var abs = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, Uri.UnescapeDataString(m.Groups[1].Value)));
            if (!File.Exists(abs)) { errors.Add($"{where}: picture {m.Groups[1].Value} does not exist"); return ""; }
            var mime = Path.GetExtension(abs).ToLowerInvariant() switch { ".svg" => "image/svg+xml", ".jpg" or ".jpeg" => "image/jpeg", _ => "image/png" };
            var caption = m.Groups[3].Success ? m.Groups[3].Value : m.Groups[2].Value;
            return $"<figure><img src=\"{DataUri(abs, mime)}\" alt=\"{m.Groups[2].Value}\"><figcaption><span class=\"fig\">Figure {label}-{++figure}</span> {caption}</figcaption></figure>";
        });

        html = html.Replace("<table>", "<div class=\"table-wrap\"><table>").Replace("</table>", "</table></div>");
        html = Regex.Replace(html, @"<blockquote>\s*<p>\[!(NOTE|TIP|WARNING|IMPORTANT|CAUTION)\]\s*", m =>
        {
            var k = m.Groups[1].Value.ToLowerInvariant();
            return $"<blockquote class=\"callout {k}\"><p class=\"callout-title\">{char.ToUpperInvariant(k[0]) + k[1..]}</p><p>";
        });
        html = Regex.Replace(html, @"<input (?:class=""[^""]*"" )?disabled=""disabled"" type=""checkbox""( checked=""checked"")? />", m =>
            $"<span class=\"box{(m.Groups[1].Success ? " checked" : "")}\" aria-hidden=\"true\"></span>");

        toc.Add(new TocEntry("chapter", key, title ?? key, label, sections));
        body.Append($"<section class=\"chapter{(inAppendices ? " appendix" : "")}\">{html}</section>\n");
    }

    if (errors.Count > 0) continue;

    var tocDepth = book["tocDepth"]?.GetValue<int>() ?? 2;
    var tocHtml = new StringBuilder("<nav class=\"toc\" id=\"contents\" aria-label=\"Contents\"><h1 class=\"toc-title\">Contents</h1><ol class=\"toc-list\">");
    foreach (var t in toc)
    {
        if (t.Kind == "part")
        {
            tocHtml.Append($"<li class=\"toc-part\"><a href=\"#{t.Id}\">{(t.Label.Length > 0 ? $"<span class=\"toc-num\">{t.Label}</span>" : "")}<span class=\"toc-text\">{Esc(t.Text)}</span></a></li>");
            continue;
        }
        tocHtml.Append($"<li class=\"toc-chapter\"><a href=\"#{t.Id}\"><span class=\"toc-num\">{Esc(t.Label)}</span><span class=\"toc-text\">{Esc(t.Text)}</span></a>");
        if (tocDepth > 1 && t.Sections.Count > 0)
            tocHtml.Append("<ol>").AppendJoin("", t.Sections.Select(s => $"<li class=\"toc-section\"><a href=\"#{s.Id}\"><span class=\"toc-num\">{Esc(s.Label)}</span><span class=\"toc-text\">{Esc(s.Text)}</span></a></li>")).Append("</ol>");
        tocHtml.Append("</li>");
    }
    tocHtml.Append("</ol></nav>");

    var icon = DataUri(Path.Combine(repoRoot, (string)conf["icon"]!), "image/svg+xml");
    var cover = $"""
<section class="cover">
  <div class="cover-band"></div>
  <div class="cover-top"><img class="cover-logo" src="{icon}" alt=""><span class="cover-product">{Esc((string)conf["product"]!)}</span></div>
  <div class="cover-main">
    <div class="cover-kicker">{Esc((string?)book["kicker"] ?? "Product documentation")}</div>
    <h1 class="cover-title">{Esc(bookTitle)}</h1>
    <p class="cover-subtitle">{Esc((string?)book["subtitle"] ?? "")}</p>
  </div>
  <div class="cover-foot">
    <div><span class="k">Version</span> {Esc(version)}</div>
    <div><span class="k">Edition</span> {Esc(dateText)}</div>
    <div><span class="k">Publisher</span> {Esc((string)conf["publisher"]!)}</div>
  </div>
</section>
""";
    var related = conf["related"]!.AsArray().Select(r => $"<li><strong>{Esc((string)r!["title"]!)}</strong>: {Esc((string)r["summary"]!)}</li>");
    var legal = $"""
<section class="legal">
  <h2 class="legal-title">{Esc(fullTitle)}</h2>
  <p>This edition documents {Esc((string)conf["product"]!)} version {Esc(version)} and was produced on {Esc(dateText)}. {Esc((string?)book["summary"] ?? "")}</p>
  <p><strong>Intended audience:</strong> {Esc((string?)book["audience"] ?? "")}</p>
  <h3>Related documentation</h3>
  <ul class="library">{string.Join("", related)}</ul>
  <h3>Conventions</h3>
  <ul class="conventions">
    <li><strong>Bold</strong> marks names in the user interface: menus, windows, buttons and fields, with <strong>Menu ▸ Item</strong> for where to find them.</li>
    <li><code>Monospace</code> marks file names, settings, commands and values you type.</li>
    <li><code>&lt;angle brackets&gt;</code> mark a value you replace, such as <code>&lt;version&gt;</code>.</li>
    <li>Commands that start with <code>sudo</code> need an administrator account; on Windows, run PowerShell <em>as Administrator</em> where a step says so.</li>
    <li>Notes, tips and warnings stand out from the text; read warnings before you act.</li>
  </ul>
  <div class="legal-small">
    <p>{Esc(Placeholders((string)conf["copyright"]!))}</p>
    <p>{Esc((string)conf["notice"]!)}</p>
  </div>
</section>
""";

    var css = File.ReadAllText(Path.Combine(here, "theme", "manual.css"));
    foreach (var font in Directory.GetFiles(Path.Combine(here, "vendor", "fonts"), "*.woff2"))
        css = css.Replace($"url(assets/{Path.GetFileName(font)})", $"url({DataUri(font, "font/woff2")})");

    string Shell(string inner, string extraHead = "") => $"""
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{Esc(fullTitle)} · {Esc(version)}</title>
<meta name="description" content="{Esc((string?)book["subtitle"] ?? "")}">
<meta name="generator" content="RizzServer manuals {Esc(version)}">
<link rel="icon" href="{icon}" type="image/svg+xml">
<style>{css}</style>
{extraHead}
</head>
{inner}
</html>
""";

    var nav = string.Join("", toc.Select(t => t.Kind == "part"
        ? $"<li class=\"nav-part\">{Esc(t.Text)}</li>"
        : $"<li><a href=\"#{t.Id}\"><span class=\"nav-num\">{Esc(t.Label)}</span>{Esc(t.Text)}</a></li>"));
    var pdfName = $"{conf["product"]}-{bookTitle.Replace(' ', '-')}.pdf";
    var htmlName = Path.ChangeExtension(pdfName, ".html");
    var script = File.ReadAllText(Path.Combine(here, "theme", "manual.js"));
    var screen = Shell($"""
<body class="screen">
<header class="bar">
  <span class="bar-brand"><img src="{icon}" alt=""><span>{Esc((string)conf["product"]!)}</span><span class="bar-sub">Manuals</span></span>
  <span class="bar-title">{Esc(bookTitle)}</span>
  <span class="bar-actions"><a class="btn" href="{pdfName}">Download PDF</a><button class="btn print-btn" type="button">Print</button></span>
</header>
<div class="wrap">
  <aside class="side"><nav aria-label="Chapters"><ol>{nav}</ol></nav></aside>
  <main class="book">{cover}{legal}{tocHtml}{body}
  <footer class="end">{Esc(fullTitle)} · version {Esc(version)} · {Esc(dateText)}</footer></main>
</div>
<script>{script}</script>
</body>
""");
    File.WriteAllText(Path.Combine(outDir, htmlName), screen);
    Console.WriteLine($"manual: {Path.GetRelativePath(repoRoot, Path.Combine(outDir, htmlName))}");

    if (!wantPdf) continue;
    var printCss = File.ReadAllText(Path.Combine(here, "theme", "print.css"))
        .Replace("{{pageSize}}", (string?)conf["pageSize"] ?? "Letter").Replace("{{bookTitle}}", fullTitle.Replace("\"", "\\\""));
    var paged = File.ReadAllText(Path.Combine(here, "vendor", "paged.polyfill.min.js"));
    var print = Shell($"<body class=\"print\">{cover}{legal}{tocHtml}<main class=\"book\">{body}</main></body>",
        $"<style>{printCss}</style><script>window.PagedConfig={{auto:true,after:function(){{window.__rizzPagedDone=true}}}};</script><script>{paged}</script>");
    var printFile = Path.Combine(outDir, $".{bookId}.print.html");
    File.WriteAllText(printFile, print);
    var pdfFile = Path.Combine(outDir, pdfName);
    try { await Pdf.PrintAsync(printFile, pdfFile); }
    finally { File.Delete(printFile); }
    Console.WriteLine($"manual: {Path.GetRelativePath(repoRoot, pdfFile)} ({new FileInfo(pdfFile).Length / 1048576.0:F1} MB)");
    if (publish)
    {
        File.Copy(pdfFile, Path.Combine(repoRoot, "docs", pdfName), overwrite: true);
        Console.WriteLine($"manual: copied to docs/{pdfName}");
    }
}

if (errors.Count > 0)
{
    Console.Error.WriteLine($"manual: {errors.Count} problem(s):\n  " + string.Join("\n  ", errors.Distinct()));
    return 1;
}
return 0;

record TocEntry(string Kind, string Id, string Text, string Label, List<TocEntry> Sections);

static class ManualPaths
{
    public static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}

/// <summary>Prints a Paged.js page to PDF through the Chrome DevTools protocol, as the RizzSCADA manuals do.</summary>
static class Pdf
{
    static string? FindChrome()
    {
        var candidates = new List<string?> { Environment.GetEnvironmentVariable("RIZZ_CHROME"), Environment.GetEnvironmentVariable("CHROME_PATH") };
        if (Directory.Exists("/opt/pw-browsers"))
            candidates.AddRange(Directory.GetDirectories("/opt/pw-browsers", "chromium-*").Select(d => Path.Combine(d, "chrome-linux64", "chrome")));
        candidates.AddRange([
            "/usr/bin/google-chrome", "/usr/bin/google-chrome-stable", "/usr/bin/chromium", "/usr/bin/chromium-browser", "/snap/bin/chromium",
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", "/Applications/Chromium.app/Contents/MacOS/Chromium",
            "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge",
            @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
        ]);
        return candidates.FirstOrDefault(c => !string.IsNullOrEmpty(c) && File.Exists(c));
    }

    public static async Task PrintAsync(string htmlFile, string pdfFile)
    {
        var chrome = FindChrome() ?? throw new InvalidOperationException("No Chrome, Chromium or Edge found (set RIZZ_CHROME to its path).");
        var profile = Directory.CreateTempSubdirectory("rizz-manual-").FullName;
        var psi = new ProcessStartInfo(chrome) { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "--headless=new", "--no-sandbox", "--disable-gpu", "--hide-scrollbars", "--allow-file-access-from-files",
                     "--remote-debugging-port=0", $"--user-data-dir={profile}", "about:blank" }) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi)!;
        try
        {
            string? wsUrl = null;
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (wsUrl is null)
            {
                var line = await proc.StandardError.ReadLineAsync() ?? throw new InvalidOperationException("The browser exited.");
                var m = Regex.Match(line, @"DevTools listening on (ws://\S+)");
                if (m.Success) wsUrl = m.Groups[1].Value;
                if (DateTime.UtcNow > deadline) throw new TimeoutException("The browser did not start.");
            }
            _ = proc.StandardError.ReadToEndAsync();

            using var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.Zero;
            await ws.ConnectAsync(new Uri(wsUrl), CancellationToken.None);
            var id = 0;
            async Task<JsonElement> Send(string method, object? parameters = null, string? session = null)
            {
                var n = ++id;
                var msg = new Dictionary<string, object?> { ["id"] = n, ["method"] = method, ["params"] = parameters ?? new { } };
                if (session is not null) msg["sessionId"] = session;
                await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(msg), WebSocketMessageType.Text, true, CancellationToken.None);
                var buffer = new byte[1 << 20];
                while (true)
                {
                    using var ms = new MemoryStream();
                    WebSocketReceiveResult r;
                    do { r = await ws.ReceiveAsync(buffer, CancellationToken.None); ms.Write(buffer, 0, r.Count); } while (!r.EndOfMessage);
                    var doc = JsonDocument.Parse(ms.ToArray()).RootElement;
                    if (!doc.TryGetProperty("id", out var got) || got.GetInt32() != n) continue;   // events and other replies
                    if (doc.TryGetProperty("error", out var err)) throw new InvalidOperationException($"{method}: {err}");
                    return doc.GetProperty("result").Clone();
                }
            }

            var target = (await Send("Target.createTarget", new { url = "about:blank" })).GetProperty("targetId").GetString();
            var session = (await Send("Target.attachToTarget", new { targetId = target, flatten = true })).GetProperty("sessionId").GetString();
            await Send("Page.enable", null, session);
            await Send("Page.navigate", new { url = new Uri(htmlFile).AbsoluteUri }, session);
            var layoutDeadline = DateTime.UtcNow.AddMinutes(5);
            while (true)
            {
                var r = await Send("Runtime.evaluate", new { expression = "window.__rizzPagedDone === true", returnByValue = true }, session);
                if (r.GetProperty("result").TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.True) break;
                if (DateTime.UtcNow > layoutDeadline) throw new TimeoutException("Page layout did not finish.");
                await Task.Delay(500);
            }
            var pdf = await Send("Page.printToPDF", new
            {
                printBackground = true, preferCSSPageSize = true, displayHeaderFooter = false,
                generateDocumentOutline = true, generateTaggedPDF = true, transferMode = "ReturnAsStream",
            }, session);
            var stream = pdf.GetProperty("stream").GetString();
            await using (var file = File.Create(pdfFile))
            {
                while (true)
                {
                    var chunk = await Send("IO.read", new { handle = stream, size = 4 * 1024 * 1024 }, session);
                    var data = chunk.GetProperty("data").GetString()!;
                    var bytes = chunk.TryGetProperty("base64Encoded", out var b64) && b64.GetBoolean() ? Convert.FromBase64String(data) : Encoding.UTF8.GetBytes(data);
                    file.Write(bytes);
                    if (chunk.GetProperty("eof").GetBoolean()) break;
                }
            }
            await Send("IO.close", new { handle = stream }, session);
        }
        finally
        {
            try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await Task.Delay(300);
            try { Directory.Delete(profile, true); } catch (IOException) { }
        }
    }
}
