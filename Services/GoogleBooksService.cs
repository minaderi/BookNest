using System.Text.Json;

namespace BookNest.Services
{
    public class BookSearchResult
    {
        public string Title { get; set; } = "";
        public string Author { get; set; } = "";
        public string Description { get; set; } = "";
        public string CoverImageUrl { get; set; } = "";
        public int PublishYear { get; set; }
        public string Category { get; set; } = "";
    }

    public class GoogleBooksService
    {
        private readonly HttpClient _http;
        private readonly string? _apiKey;

        public GoogleBooksService(HttpClient http, IConfiguration config)
        {
            _http = http;
            _apiKey = config["GoogleBooks:ApiKey"];
        }

        // Ana sayfa için: kitap adı + yazara göre kapak adresi bulur, bulamazsa "" döner
        public async Task<string> FindCoverAsync(string title, string author, CancellationToken ct = default)
        {
            var kesin = await SearchAsync($"intitle:\"{title}\" inauthor:\"{author}\"", ct);
            var kapak = kesin.Select(r => r.CoverImageUrl).FirstOrDefault(u => !string.IsNullOrEmpty(u));
            if (!string.IsNullOrEmpty(kapak)) return kapak;

            var genis = await SearchAsync($"{title} {author}", ct);
            kapak = genis.Select(r => r.CoverImageUrl).FirstOrDefault(u => !string.IsNullOrEmpty(u));
            return kapak ?? "";
        }

        // Önce Google Books'ta arar. Google hata verirse (ör. günlük kota doldu)
        // ya da hiç sonuç bulamazsa aynı aramayı Open Library'de yapar.
        public async Task<List<BookSearchResult>> SearchAsync(string query, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(query)) return new List<BookSearchResult>();

            List<BookSearchResult> results;
            try
            {
                results = await SearchGoogleAsync(query, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                results = new List<BookSearchResult>();
            }

            if (results.Count > 0) return results;

            try
            {
                return await SearchOpenLibraryAsync(query, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new List<BookSearchResult>();
            }
        }

        // Open Library: anahtar gerektirmez, Türkçe kitapları da bulur
        private async Task<List<BookSearchResult>> SearchOpenLibraryAsync(string query, CancellationToken ct)
        {
            var results = new List<BookSearchResult>();

            var url = "https://openlibrary.org/search.json"
                    + $"?q={Uri.EscapeDataString(query)}&limit=10"
                    + "&fields=title,author_name,first_publish_year,cover_i,subject,first_sentence";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("BookNest/1.0"); // Open Library istekte bir isim istiyor

            using var response = await _http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return results;

            using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            if (!doc.RootElement.TryGetProperty("docs", out var docs)) return results;

            foreach (var item in docs.EnumerateArray())
            {
                var title = item.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                if (title == "") continue;

                var author = "";
                if (item.TryGetProperty("author_name", out var a) && a.ValueKind == JsonValueKind.Array)
                    author = string.Join(", ", a.EnumerateArray().Select(x => x.GetString()));

                var description = "";
                if (item.TryGetProperty("first_sentence", out var fs) && fs.ValueKind == JsonValueKind.Array && fs.GetArrayLength() > 0)
                    description = fs[0].GetString() ?? "";

                var year = item.TryGetProperty("first_publish_year", out var y) && y.ValueKind == JsonValueKind.Number
                    ? y.GetInt32() : 0;

                var category = "";
                if (item.TryGetProperty("subject", out var s) && s.ValueKind == JsonValueKind.Array && s.GetArrayLength() > 0)
                    category = s[0].GetString() ?? "";

                var cover = item.TryGetProperty("cover_i", out var ci) && ci.ValueKind == JsonValueKind.Number
                    ? $"https://covers.openlibrary.org/b/id/{ci.GetInt64()}-L.jpg" : "";

                results.Add(new BookSearchResult
                {
                    Title = title,
                    Author = author,
                    Description = description,
                    CoverImageUrl = cover,
                    PublishYear = year,
                    Category = category
                });
            }

            return results;
        }

        private async Task<List<BookSearchResult>> SearchGoogleAsync(string query, CancellationToken ct)
        {
            var results = new List<BookSearchResult>();

            var url = "https://www.googleapis.com/books/v1/volumes"
                    + $"?q={Uri.EscapeDataString(query)}&maxResults=10&printType=books";
            if (!string.IsNullOrEmpty(_apiKey))
                url += $"&key={Uri.EscapeDataString(_apiKey)}";

            using var response = await _http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) return results;

            using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            if (!doc.RootElement.TryGetProperty("items", out var items)) return results;

            foreach (var item in items.EnumerateArray())
            {
                if (!item.TryGetProperty("volumeInfo", out var info)) continue;

                var title = info.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                if (title == "") continue;

                var author = "";
                if (info.TryGetProperty("authors", out var a) && a.ValueKind == JsonValueKind.Array)
                    author = string.Join(", ", a.EnumerateArray().Select(x => x.GetString()));

                var description = info.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";

                var year = 0;
                if (info.TryGetProperty("publishedDate", out var p))
                {
                    var date = p.GetString() ?? "";
                    if (date.Length >= 4) int.TryParse(date.Substring(0, 4), out year);
                }

                var category = "";
                if (info.TryGetProperty("categories", out var c) && c.ValueKind == JsonValueKind.Array && c.GetArrayLength() > 0)
                    category = c[0].GetString() ?? "";

                var cover = "";
                if (info.TryGetProperty("imageLinks", out var img) && img.TryGetProperty("thumbnail", out var th))
                    cover = (th.GetString() ?? "").Replace("http://", "https://").Replace("&edge=curl", "").Replace("zoom=1", "zoom=2");

                results.Add(new BookSearchResult
                {
                    Title = title,
                    Author = author,
                    Description = description,
                    CoverImageUrl = cover,
                    PublishYear = year,
                    Category = category
                });
            }

            return results;
        }
    }
}