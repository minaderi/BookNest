using System.ComponentModel.DataAnnotations;
using BookNest.Data;
using BookNest.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BookNest.Controllers.Api
{
    // Flutter uygulamasının kullandığı kitap API'si.
    // Web sitesiyle aynı AppDbContext'i, yani aynı MSSQL veritabanını kullanır.
    [ApiController]
    [Route("api/books")]
    public class BooksApiController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _env; // kitaplar.json'un yerini bulmak için

        public BooksApiController(AppDbContext context, IWebHostEnvironment env)
        {
            _context = context;
            _env = env;
        }

        // GET /api/books  -> tüm kitaplar
        // GET /api/books?q=dracula -> başlıkta veya yazarda arama
        [HttpGet]
        public async Task<ActionResult<IEnumerable<BookDto>>> GetAll([FromQuery] string? q)
        {
            var query = _context.Books.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(q))
            {
                var aranan = q.Trim();
                query = query.Where(b => b.Title.Contains(aranan) || b.Author.Contains(aranan));
            }

            var books = await query
                .OrderBy(b => b.Category.Name)
                .ThenBy(b => b.Title)
                .Select(b => new BookDto(
                    b.Id, b.Title, b.Author, b.Description, b.CoverImageUrl,
                    b.PublishYear, b.Category.Name))
                .ToListAsync();

            return Ok(books);
        }

        // GET /api/books/5 -> tek kitap
        [HttpGet("{id:int}")]
        public async Task<ActionResult<BookDto>> Get(int id)
        {
            var book = await _context.Books
                .AsNoTracking()
                .Where(b => b.Id == id)
                .Select(b => new BookDto(
                    b.Id, b.Title, b.Author, b.Description, b.CoverImageUrl,
                    b.PublishYear, b.Category.Name))
                .FirstOrDefaultAsync();

            return book is null ? NotFound() : Ok(book);
        }

        // GET /api/books/categories -> kategori adları (uygulamadaki ekleme formu için)
        [HttpGet("categories")]
        public async Task<ActionResult<IEnumerable<string>>> GetCategories()
        {
            var names = await _context.Categories
                .AsNoTracking()
                .OrderBy(c => c.Name)
                .Select(c => c.Name)
                .ToListAsync();

            return Ok(names);
        }

        // POST /api/books -> yeni kitap ekler (sadece admin)
        [HttpPost]
        [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Roles = "Admin")]
        public async Task<ActionResult<BookDto>> Create(KitapIstegi request)
        {
            var title = Truncate(request.Title.Trim(), 200);
            var author = Truncate(request.Author.Trim(), 150);

            // Aynı kitap varsa tekrar ekleme
            var exists = await _context.Books
                .AnyAsync(b => b.Title == title && b.Author == author);
            if (exists)
                return Conflict(new { message = $"\"{title}\" zaten kayıtlı." });

            var book = new Book
            {
                Title = title,
                Author = author,
                Description = request.Description?.Trim() ?? "",
                CoverImageUrl = request.CoverImageUrl?.Trim() ?? "",
                PublishYear = request.PublishYear ?? 0,
                Category = await KategoriBulVeyaOlustur(request.Category)
            };

            _context.Books.Add(book);
            await _context.SaveChangesAsync();

            // Ortak listeleri güncelle (Import sayfasıyla aynı)
            await KitapDosyasi.YazAsync(_context, _env.ContentRootPath);
            await SilinenKitaplar.CikarAsync(title, author, _env.ContentRootPath);

            return CreatedAtAction(nameof(Get), new { id = book.Id }, DtoYap(book));
        }

        // PUT /api/books/5 -> kitabı düzenler (sadece admin)
        [HttpPut("{id:int}")]
        [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Roles = "Admin")]
        public async Task<ActionResult<BookDto>> Update(int id, KitapIstegi request)
        {
            var book = await _context.Books.FirstOrDefaultAsync(b => b.Id == id);
            if (book == null)
                return NotFound();

            var title = Truncate(request.Title.Trim(), 200);
            var author = Truncate(request.Author.Trim(), 150);

            // Başka bir kitap zaten bu başlık ve yazarla kayıtlıysa izin verme
            var cakisma = await _context.Books
                .AnyAsync(b => b.Id != id && b.Title == title && b.Author == author);
            if (cakisma)
                return Conflict(new { message = $"\"{title}\" zaten kayıtlı." });

            book.Title = title;
            book.Author = author;
            book.Description = request.Description?.Trim() ?? "";
            book.CoverImageUrl = request.CoverImageUrl?.Trim() ?? "";
            book.PublishYear = request.PublishYear ?? 0;
            book.Category = await KategoriBulVeyaOlustur(request.Category);

            await _context.SaveChangesAsync();
            await KitapDosyasi.YazAsync(_context, _env.ContentRootPath);

            return Ok(DtoYap(book));
        }

        // DELETE /api/books/5 -> kitabı ve ona bağlı her şeyi siler (sadece admin)
        [HttpDelete("{id:int}")]
        [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Roles = "Admin")]
        public async Task<IActionResult> Delete(int id)
        {
            var book = await _context.Books.FirstOrDefaultAsync(b => b.Id == id);
            if (book == null)
                return NotFound();

            var title = book.Title;
            var author = book.Author;

            // Puan, yorum, beğeni, yanıt ve raf kayıtları veritabanı tarafından otomatik silinir
            _context.Books.Remove(book);
            await _context.SaveChangesAsync();

            // Admin panelindeki silmeyle aynı: arkadaşların çektiğinde onlarda da silinsin
            await KitapDosyasi.YazAsync(_context, _env.ContentRootPath);
            await SilinenKitaplar.EkleAsync(title, author, _env.ContentRootPath);

            return NoContent();
        }

        // ---------------- KAPAK RESİMLERİ ----------------

        private static readonly HttpClient _http = new();

        // Sadece kitap kapağı sitelerine izin ver (başka adresler için kullanılamasın)
        private static readonly string[] _izinliSiteler =
        {
            "books.google.com",
            "books.googleusercontent.com",
            "covers.openlibrary.org",
            "archive.org"
        };

        // GET /api/books/cover?url=... -> kapak resmini web üzerinden verir.
        // Chrome'da Google Books resimleri Flutter'a doğrudan verilmiyor (CORS),
        // bu yüzden resmi web indirip uygulamaya iletiyor.
        [HttpGet("cover")]
        public async Task<IActionResult> Cover([FromQuery] string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var adres) ||
                (adres.Scheme != Uri.UriSchemeHttps && adres.Scheme != Uri.UriSchemeHttp) ||
                !_izinliSiteler.Any(s => adres.Host == s || adres.Host.EndsWith("." + s)))
            {
                return BadRequest();
            }

            try
            {
                using var cevap = await _http.GetAsync(adres);
                if (!cevap.IsSuccessStatusCode) return NotFound();

                var tur = cevap.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
                if (!tur.StartsWith("image/")) return NotFound();

                var resim = await cevap.Content.ReadAsByteArrayAsync();
                Response.Headers.CacheControl = "public, max-age=86400"; // 1 gün önbellek
                return File(resim, tur);
            }
            catch (HttpRequestException)
            {
                return NotFound();
            }
        }

        // ---------------- YARDIMCILAR ----------------

        // Kategori yoksa oluşturur
        private async Task<Category> KategoriBulVeyaOlustur(string? ad)
        {
            var kategoriAdi = Truncate(string.IsNullOrWhiteSpace(ad) ? "Diğer" : ad.Trim(), 100);

            var kategori = await _context.Categories.FirstOrDefaultAsync(c => c.Name == kategoriAdi);
            if (kategori == null)
            {
                kategori = new Category { Name = kategoriAdi };
                _context.Categories.Add(kategori);
            }
            return kategori;
        }

        private static BookDto DtoYap(Book b) =>
            new(b.Id, b.Title, b.Author, b.Description, b.CoverImageUrl, b.PublishYear, b.Category.Name);

        private static string Truncate(string value, int max)
            => value.Length <= max ? value : value.Substring(0, max);
    }

    // API'nin döndürdüğü kitap bilgisi
    public record BookDto(
        int Id,
        string Title,
        string Author,
        string Description,
        string CoverImageUrl,
        int PublishYear,
        string Category);

    // Kitap eklerken ve düzenlerken gönderilen bilgi
    public class KitapIstegi
    {
        [Required, MaxLength(200)]
        public string Title { get; set; } = "";

        [Required, MaxLength(150)]
        public string Author { get; set; } = "";

        public string? Description { get; set; }
        public string? CoverImageUrl { get; set; }

        [Range(0, 3000)]
        public int? PublishYear { get; set; }

        public string? Category { get; set; }
    }
}