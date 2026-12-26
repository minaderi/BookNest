using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using BookNest.Data;
using BookNest.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BookNest.Controllers.Api
{
    // Giriş yapan kullanıcının kendi kitapları: raflar, favoriler, okuma hedefi ve profil.
    // Web sitesindeki My Books ve Challenge sayfalarıyla aynı tabloları kullanır.
    // Hepsi giriş (token) gerektirir.
    [ApiController]
    [Route("api")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    public class MyBooksApiController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly UserManager<IdentityUser> _userManager;

        private const string GecersizRaf =
            "Status şunlardan biri olmalı: WantToRead, CurrentlyReading, Read, DidNotFinish";

        public MyBooksApiController(AppDbContext context, UserManager<IdentityUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        // Token'daki kullanıcı numarası
        private string KullaniciId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

        // ---------------- RAFLAR ----------------

        // GET /api/shelves -> raflardaki tüm kitaplar
        // GET /api/shelves?status=Read -> sadece bir raf
        [HttpGet("shelves")]
        public async Task<ActionResult<List<RafKitabiDto>>> GetShelves([FromQuery] string? status)
        {
            if (status != null && !Raflar.GecerliMi(status))
                return BadRequest(new { message = GecersizRaf });

            var userId = KullaniciId;
            var query = _context.UserBooks
                .AsNoTracking()
                .Where(u => u.UserId == userId && u.Status != "");

            if (status != null)
                query = query.Where(u => u.Status == status);

            var kitaplar = await query
                .OrderBy(u => u.Book.Title)
                .Select(u => new RafKitabiDto(
                    u.BookId, u.Book.Title, u.Book.Author, u.Book.CoverImageUrl,
                    u.Status, u.IsFavorite, u.ReadDate))
                .ToListAsync();

            return Ok(kitaplar);
        }

        // PUT /api/shelves/5 -> kitabı bir rafa koyar (zaten bir raftaysa rafını değiştirir)
        [HttpPut("shelves/{bookId:int}")]
        public async Task<IActionResult> SetShelf(int bookId, RafIstegi istek)
        {
            if (!Raflar.GecerliMi(istek.Status))
                return BadRequest(new { message = GecersizRaf });

            if (!await _context.Books.AnyAsync(b => b.Id == bookId))
                return NotFound();

            var userId = KullaniciId;
            var kayit = await _context.UserBooks
                .FirstOrDefaultAsync(u => u.BookId == bookId && u.UserId == userId);

            if (kayit == null)
            {
                kayit = new UserBook { UserId = userId, BookId = bookId, Status = "" };
                _context.UserBooks.Add(kayit);
            }

            kayit.Status = istek.Status;
            // "Read" rafına konunca okunma tarihi yazılır (okuma hedefi bunu sayar)
            kayit.ReadDate = istek.Status == Raflar.Okudum
                ? (kayit.ReadDate ?? DateTime.Now)
                : null;

            await _context.SaveChangesAsync();
            return NoContent();
        }

        // DELETE /api/shelves/5 -> kitabı raftan çıkarır (favoriyse favorilerde kalır)
        [HttpDelete("shelves/{bookId:int}")]
        public async Task<IActionResult> RemoveFromShelf(int bookId)
        {
            var userId = KullaniciId;
            var kayit = await _context.UserBooks
                .FirstOrDefaultAsync(u => u.BookId == bookId && u.UserId == userId);

            if (kayit == null)
                return NoContent();

            if (kayit.IsFavorite)
            {
                kayit.Status = "";
                kayit.ReadDate = null;
            }
            else
            {
                _context.UserBooks.Remove(kayit);
            }

            await _context.SaveChangesAsync();
            return NoContent();
        }

        // ---------------- FAVORİLER ----------------

        // GET /api/favorites -> favori kitaplar
        [HttpGet("favorites")]
        public async Task<ActionResult<List<RafKitabiDto>>> GetFavorites()
        {
            var userId = KullaniciId;
            var kitaplar = await _context.UserBooks
                .AsNoTracking()
                .Where(u => u.UserId == userId && u.IsFavorite)
                .OrderBy(u => u.Book.Title)
                .Select(u => new RafKitabiDto(
                    u.BookId, u.Book.Title, u.Book.Author, u.Book.CoverImageUrl,
                    u.Status, u.IsFavorite, u.ReadDate))
                .ToListAsync();

            return Ok(kitaplar);
        }

        // POST /api/favorites/5 -> favorilere ekler
        [HttpPost("favorites/{bookId:int}")]
        public async Task<IActionResult> AddFavorite(int bookId)
        {
            if (!await _context.Books.AnyAsync(b => b.Id == bookId))
                return NotFound();

            var userId = KullaniciId;
            var kayit = await _context.UserBooks
                .FirstOrDefaultAsync(u => u.BookId == bookId && u.UserId == userId);

            if (kayit == null)
            {
                _context.UserBooks.Add(new UserBook
                {
                    UserId = userId,
                    BookId = bookId,
                    Status = "",      // rafta değil, sadece favori
                    IsFavorite = true
                });
            }
            else
            {
                kayit.IsFavorite = true;
            }

            await _context.SaveChangesAsync();
            return NoContent();
        }

        // DELETE /api/favorites/5 -> favorilerden çıkarır (raftaysa rafta kalır)
        [HttpDelete("favorites/{bookId:int}")]
        public async Task<IActionResult> RemoveFavorite(int bookId)
        {
            var userId = KullaniciId;
            var kayit = await _context.UserBooks
                .FirstOrDefaultAsync(u => u.BookId == bookId && u.UserId == userId);

            if (kayit == null || !kayit.IsFavorite)
                return NoContent();

            if (string.IsNullOrEmpty(kayit.Status))
            {
                // Rafta değil, sadece favoriydi: kaydı tamamen sil
                _context.UserBooks.Remove(kayit);
            }
            else
            {
                kayit.IsFavorite = false;
            }

            await _context.SaveChangesAsync();
            return NoContent();
        }

        // ---------------- OKUMA HEDEFİ ----------------

        // GET /api/reading-goal -> bu yılın hedefi ve okunan kitap sayısı
        // GET /api/reading-goal?year=2025 -> başka bir yıl
        [HttpGet("reading-goal")]
        public async Task<ActionResult<OkumaHedefiDto>> GetReadingGoal([FromQuery] int? year)
        {
            var yil = year ?? DateTime.Now.Year;
            var userId = KullaniciId;

            var hedef = await _context.ReadingGoals
                .AsNoTracking()
                .FirstOrDefaultAsync(g => g.UserId == userId && g.Year == yil);

            var okunan = await _context.UserBooks
                .CountAsync(u => u.UserId == userId
                              && u.Status == Raflar.Okudum
                              && u.ReadDate != null
                              && u.ReadDate.Value.Year == yil);

            return Ok(new OkumaHedefiDto(yil, hedef?.Target, okunan));
        }

        // PUT /api/reading-goal -> hedef koyar ya da değiştirir
        [HttpPut("reading-goal")]
        public async Task<IActionResult> SetReadingGoal(HedefIstegi istek)
        {
            var yil = istek.Year ?? DateTime.Now.Year;
            var userId = KullaniciId;

            var hedef = await _context.ReadingGoals
                .FirstOrDefaultAsync(g => g.UserId == userId && g.Year == yil);

            if (hedef == null)
            {
                _context.ReadingGoals.Add(new ReadingGoal { UserId = userId, Year = yil, Target = istek.Target });
            }
            else
            {
                hedef.Target = istek.Target;
            }

            await _context.SaveChangesAsync();
            return NoContent();
        }

        // ---------------- PUANLAR ----------------

        // GET /api/my-reviews -> giriş yapan kişinin tüm puanları ve yorumları.
        // Mobil uygulama puanları tek istekte yükleyebilsin diye.
        // Kaydetmek ve silmek için ReviewsApiController kullanılır.
        [HttpGet("my-reviews")]
        public async Task<ActionResult<List<BenimYorumumDto>>> GetMyReviews()
        {
            var userId = KullaniciId;
            var yorumlar = await _context.Reviews
                .AsNoTracking()
                .Where(r => r.UserId == userId)
                .Select(r => new BenimYorumumDto(r.Id, r.BookId, r.Rating, r.Comment))
                .ToListAsync();

            return Ok(yorumlar);
        }

        // ---------------- PROFİL ----------------

        // GET /api/users/me -> giriş yapan kişinin bilgileri ve sayıları
        [HttpGet("users/me")]
        public async Task<ActionResult<ProfilDto>> GetMe()
        {
            var user = await _userManager.FindByIdAsync(KullaniciId);
            if (user == null)
                return Unauthorized();

            var kayitlar = await _context.UserBooks
                .AsNoTracking()
                .Where(u => u.UserId == user.Id)
                .Select(u => new { u.Status, u.IsFavorite })
                .ToListAsync();

            var yorumSayisi = await _context.Reviews.CountAsync(r => r.UserId == user.Id);

            return Ok(new ProfilDto(
                user.UserName ?? "",
                user.Email ?? "",
                await _userManager.IsInRoleAsync(user, "Admin"),
                kayitlar.Count(k => k.Status == Raflar.OkumakIstiyorum),
                kayitlar.Count(k => k.Status == Raflar.Okuyorum),
                kayitlar.Count(k => k.Status == Raflar.Okudum),
                kayitlar.Count(k => k.Status == Raflar.YarimBiraktim),
                kayitlar.Count(k => k.IsFavorite),
                yorumSayisi));
        }
    }

    // Raftaki / favorideki bir kitap
    public record RafKitabiDto(int BookId, string Title, string Author, string CoverImageUrl,
        string Status, bool IsFavorite, DateTime? ReadDate);

    // Rafa koyarken gönderilen bilgi
    public class RafIstegi
    {
        [Required]
        public string Status { get; set; } = "";   // WantToRead, CurrentlyReading, Read, DidNotFinish
    }

    // Okuma hedefi özeti (Target null ise o yıl için hedef konmamış)
    public record OkumaHedefiDto(int Year, int? Target, int ReadCount);

    // Hedef koyarken gönderilen bilgi
    public class HedefIstegi
    {
        [Range(1, 1000)]
        public int Target { get; set; }

        public int? Year { get; set; }   // boş bırakılırsa bu yıl
    }

    // Kişinin bir kitaba verdiği puan ve yorum
    public record BenimYorumumDto(int Id, int BookId, int Rating, string Comment);

    // Profil bilgisi
    public record ProfilDto(string UserName, string Email, bool IsAdmin,
        int WantToRead, int CurrentlyReading, int Read, int DidNotFinish,
        int Favorites, int Reviews);
}