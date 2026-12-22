// Renders the 3D film in web/ with Microsoft Edge on the local GPU.
// Usage: Film <output folder> "<page query>"
//   mode=still&t=1,5,8&spp=128&w=960     single frames as PNG
//   mode=frames&from=0&to=960&spp=256    numbered frames; existing ones are skipped
//   mode=encode&name=film.mp4&captions=1 frames to H.264 MP4
//   mode=webp&name=film.webp&w=1280&q=60 frames to an animated WebP
using System.Diagnostics;
using System.Net;

if (args.Length < 2) { Console.Error.WriteLine("Usage: Film <output folder> \"<page query>\""); return 2; }
var output = Path.GetFullPath(args[0]);
Directory.CreateDirectory(output);
var root = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(root, "AutoTVSwitch.slnx"))) root = Path.GetDirectoryName(root) ?? throw new Exception("Repository not found.");
var web = Path.Combine(root, "tools", "Film", "web");
var images = Path.Combine(root, "docs", "images");

var Origin = $"http://localhost:{Environment.GetEnvironmentVariable("FILM_PORT") ?? "8791"}/";
using var listener = new HttpListener();
listener.Prefixes.Add(Origin);
listener.Start();

var profile = Path.Combine(Path.GetTempPath(), $"AutoTVSwitch_Film_{Environment.ProcessId}");
var edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
var start = new ProcessStartInfo(edge) { UseShellExecute = false };
foreach (var a in new[] { "--headless=new", "--use-angle=" + (Environment.GetEnvironmentVariable("FILM_ANGLE") ?? "d3d11"), "--enable-logging=stderr", "--no-first-run", "--disable-extensions", "--disable-background-timer-throttling",
    "--force-color-profile=srgb", $"--user-data-dir={profile}", $"{Origin}film.html?{args[1]}" }) start.ArgumentList.Add(a);
using var browser = Process.Start(start)!;

string Safe(string folder, string name) => Path.Combine(folder, Path.GetFileName(name));
var exit = 0;
try
{
    while (true)
    {
        var next = listener.GetContextAsync();
        if (!next.Wait(TimeSpan.FromSeconds(90))) { Console.Error.WriteLine("No sign of life from the page for 90 s."); exit = 1; break; }
        var context = next.Result;
        var path = Uri.UnescapeDataString(context.Request.Url!.AbsolutePath);
        var response = context.Response;
        var done = false;
        try
        {
            if (context.Request.HttpMethod == "POST")
            {
                if (path.StartsWith("/out/"))
                {
                    var target = Safe(output, path);
                    using (var file = File.Create(target + ".part")) context.Request.InputStream.CopyTo(file);
                    File.Move(target + ".part", target, true);
                }
                else
                {
                    var text = new StreamReader(context.Request.InputStream).ReadToEnd();
                    Console.WriteLine(text);
                    if (path == "/done") done = true;
                    if (path == "/fail") { done = true; exit = 1; }
                }
            }
            else
            {
                var file = path.StartsWith("/img/") ? Safe(images, path) : path.StartsWith("/out/") ? Safe(output, path) : Safe(web, path);
                if (File.Exists(file))
                {
                    response.ContentType = Path.GetExtension(file) switch { ".html" => "text/html; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".png" => "image/png", _ => "text/plain; charset=utf-8" };
                    response.Headers["Cache-Control"] = "no-store";
                    using var stream = File.OpenRead(file);
                    response.ContentLength64 = stream.Length;
                    if (context.Request.HttpMethod != "HEAD") stream.CopyTo(response.OutputStream);
                }
                else response.StatusCode = 404;
            }
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); }
        try { response.Close(); } catch { }
        if (done) break;
    }
}
finally
{
    try { browser.Kill(true); browser.WaitForExit(5000); } catch { }
    try { Directory.Delete(profile, true); } catch { }
}
return exit;
