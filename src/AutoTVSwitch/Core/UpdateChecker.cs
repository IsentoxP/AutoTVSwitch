using System;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AutoTVSwitch.Core
{
    public enum UpdateStatus { UpToDate, UpdateAvailable, Error }

    public sealed class UpdateCheckResult
    {
        public UpdateStatus Status { get; init; }
        public string Message { get; init; } = "";
        public string LatestVersion { get; init; } = "";
        public string ReleaseUrl { get; init; } = "";
    }

    /// <summary>
    /// On-demand GitHub Releases update check. Only invoked when the user clicks "Check for Updates";
    /// performs zero background network requests or telemetry.
    /// </summary>
    public static class UpdateChecker
    {
        private const string LatestReleaseApiUrl = "https://api.github.com/repos/IsentoxP/AutoTVSwitch/releases/latest";
        private const string ReleasesPageUrl = "https://github.com/IsentoxP/AutoTVSwitch/releases";

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"AutoTVSwitch/{CurrentVersionText}");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        public static Version CurrentVersion
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v != null ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);
            }
        }

        public static string CurrentVersionText => $"{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

        public static async Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
        {
            try
            {
                using var resp = await Http.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult
                    {
                        Status = UpdateStatus.Error,
                        Message = $"Could not check for updates (HTTP {(int)resp.StatusCode})."
                    };
                }
                var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return ParseReleaseJson(json, CurrentVersion);
            }
            catch (TaskCanceledException)
            {
                return new UpdateCheckResult
                {
                    Status = UpdateStatus.Error,
                    Message = "Update check timed out. Check your internet connection."
                };
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult
                {
                    Status = UpdateStatus.Error,
                    Message = "Could not check for updates: " + ex.Message
                };
            }
        }

        internal static Version? ParseVersion(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Trim().TrimStart('v', 'V');
            int dash = s.IndexOfAny(new[] { '-', '+' });
            if (dash > 0) s = s[..dash];
            if (!Version.TryParse(s, out var v)) return null;
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }

        internal static bool IsSafeReleaseUrl(string? url) =>
            !string.IsNullOrWhiteSpace(url) &&
            url.StartsWith("https://github.com/IsentoxP/AutoTVSwitch/", StringComparison.OrdinalIgnoreCase);

        internal static UpdateCheckResult ParseReleaseJson(string json, Version current)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                string? tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
                string? htmlUrl = root.TryGetProperty("html_url", out var u) ? u.GetString() : null;

                var latest = ParseVersion(tag);
                if (latest == null)
                {
                    return new UpdateCheckResult
                    {
                        Status = UpdateStatus.Error,
                        Message = "Could not read latest release version from GitHub."
                    };
                }

                string latestText = $"{latest.Major}.{latest.Minor}.{latest.Build}";
                string currentText = $"{current.Major}.{current.Minor}.{current.Build}";
                string safeUrl = IsSafeReleaseUrl(htmlUrl) ? htmlUrl! : ReleasesPageUrl;

                if (latest > current)
                {
                    return new UpdateCheckResult
                    {
                        Status = UpdateStatus.UpdateAvailable,
                        LatestVersion = latestText,
                        ReleaseUrl = safeUrl,
                        Message = $"Update available: v{latestText} (installed: v{currentText})."
                    };
                }

                return new UpdateCheckResult
                {
                    Status = UpdateStatus.UpToDate,
                    LatestVersion = latestText,
                    ReleaseUrl = safeUrl,
                    Message = $"You are up to date (v{currentText})."
                };
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult
                {
                    Status = UpdateStatus.Error,
                    Message = "Could not parse GitHub release response: " + ex.Message
                };
            }
        }
    }
}
