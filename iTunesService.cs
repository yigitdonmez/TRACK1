using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;

public class QuizQuestion {
    public string AudioUrl { get; set; } = "";
    public string CorrectAnswer { get; set; } = "";
    public List<string> Options { get; set; } = new();
    public string CoverUrl { get; set; } = "";
}

public class ITunesService {
    private static readonly HttpClient _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

    // iTunes Search API dakikada ~20 istekle sınırlı. Aynı aramanın sonucunu kısa süre saklıyoruz:
    // kategori önerisindeki sayım isteği ile oyun boyunca sorulan sorular aynı yanıtı kullanır.
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);
    private const int MaxFetchAttempts = 2;

    private readonly IMemoryCache _cache;
    private readonly ILogger<ITunesService> _logger;

    public ITunesService(IMemoryCache cache, ILogger<ITunesService> logger) {
        _cache = cache;
        _logger = logger;
    }

    // Sayım ve soru aynı URL'yi kullanır ki önbellek ortak olsun. iTunes en fazla limit=200 kabul eder.
    private static string BuildUrl(string mode, string value) {
        string term = Uri.EscapeDataString(value);
        return mode == "Artist"
            ? $"https://itunes.apple.com/search?term={term}&entity=song&attribute=artistTerm&limit=200&country=TR"
            : $"https://itunes.apple.com/search?term={term}&entity=song&limit=200&country=TR";
    }

    private async Task<string?> FetchAsync(string mode, string value) {
        string url = BuildUrl(mode, value);
        if (_cache.TryGetValue(url, out string? cached) && cached != null) return cached;

        for (int attempt = 1; attempt <= MaxFetchAttempts; attempt++) {
            try {
                string json = await _httpClient.GetStringAsync(url);
                _cache.Set(url, json, CacheDuration);
                return json;
            } catch (Exception ex) {
                _logger.LogWarning(ex, "iTunes isteği başarısız (deneme {Attempt}/{Max}): {Mode} / {Value}", attempt, MaxFetchAttempts, mode, value);
                if (attempt < MaxFetchAttempts) await Task.Delay(1000);
            }
        }
        return null;
    }

    private static string GetString(JsonElement el, string property) =>
        el.TryGetProperty(property, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

    private static bool HasPreview(JsonElement t) =>
        t.TryGetProperty("previewUrl", out var p) && p.ValueKind == JsonValueKind.String;

    private static bool IsMatch(JsonElement t, string mode, string value) {
        string field = mode == "Artist" ? "artistName" : "primaryGenreName";
        return GetString(t, field).Contains(value, StringComparison.OrdinalIgnoreCase);
    }

    // playedAnswers: odaya özel, bu oyunda çalınmış şarkılar (cevap metniyle tutulur; aynı şarkının
    // farklı albümlerdeki kopyaları farklı trackId'ye sahip olduğundan id ile tutmak tekrarları engellemiyordu).
    public async Task<QuizQuestion?> GetQuestionAsync(string mode, string value, HashSet<string> playedAnswers) {
        string? json = await FetchAsync(mode, value);
        if (json == null) return null;

        try {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results)) return null;

            string GetFormat(JsonElement el) => mode == "Artist"
                ? GetString(el, "trackName")
                : $"{GetString(el, "artistName")} - {GetString(el, "trackName")}";

            var allTracks = results.EnumerateArray().Where(HasPreview).ToList();
            var validTracks = allTracks
                .Where(t => IsMatch(t, mode, value))
                .Where(t => GetString(t, "trackName") != "" && !playedAnswers.Contains(GetFormat(t)))
                .ToList();

            if (validTracks.Count == 0) return null;

            var random = Random.Shared;
            var correctTrack = validTracks[random.Next(validTracks.Count)];
            string correctTrackName = GetFormat(correctTrack);
            playedAnswers.Add(correctTrackName);

            string previewUrl = GetString(correctTrack, "previewUrl");
            string coverUrl = GetString(correctTrack, "artworkUrl100").Replace("100x100bb", "800x800bb");

            var options = allTracks
                .Select(GetFormat)
                .Where(name => name != correctTrackName && !string.IsNullOrWhiteSpace(name))
                .Distinct()
                .OrderBy(x => random.Next())
                .Take(3)
                .ToList();

            options.Add(correctTrackName);
            return new QuizQuestion {
                AudioUrl = previewUrl,
                CorrectAnswer = correctTrackName,
                Options = options.OrderBy(x => random.Next()).ToList(),
                CoverUrl = coverUrl
            };
        } catch (Exception ex) {
            _logger.LogError(ex, "iTunes yanıtı işlenemedi: {Mode} / {Value}", mode, value);
            return null;
        }
    }

    // -1 döner: servis yanıt vermedi (0 şarkı ile karıştırılmasın diye ayrı tutuluyor).
    public async Task<int> GetTrackCountAsync(string mode, string value) {
        string? json = await FetchAsync(mode, value);
        if (json == null) return -1;

        try {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results)) return 0;
            return results.EnumerateArray().Count(t => HasPreview(t) && IsMatch(t, mode, value));
        } catch (Exception ex) {
            _logger.LogError(ex, "iTunes yanıtı işlenemedi: {Mode} / {Value}", mode, value);
            return -1;
        }
    }
}
