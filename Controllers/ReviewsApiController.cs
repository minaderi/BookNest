using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using BookNest.Data;
using BookNest.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BookNest.Controllers.Api
{
    // Yorum ve puan API'si. Web sitesindeki kitap detay sayfasıyla aynı tabloyu kullanır:
    // mobilde yazılan yorum webde, webde yazılan mobilde görünür.
    [ApiController]
    [Route("api")]
    public class ReviewsApiController : ControllerBase
    {
        private readonly AppDbContext _context;

        public ReviewsApiController(AppDbContext context)
        {
            _context = context;
        }

        // GET /api/books/5/reviews -> kitabın puan ortalaması ve yorumları (giriş gerekmez)
        [HttpGet("books/{bookId:int}/reviews")]
        public async Task<ActionResult<YorumListesi>> GetAll(int bookId)
        {
            if (!await _context.Books.AnyAsync(b => b.Id == bookId))
                return NotFound();

            var yorumlar = await _context.Reviews
                .AsNoTracking()
                .Where(r => r.BookId == bookId)
                .OrderByDescending(r => r.Id)
                .Select(r => new YorumDto(
                    r.Id,
                    r.User.UserName ?? "",
                    r.Rating,
                    r.Comment,
                    _context.ReviewLikes.Count(l => l.ReviewId == r.Id),
                    _context.ReviewReplies.Count(y => y.ReviewId == r.Id)))
                .ToListAsync();

            var ortalama = yorumlar.Count == 0 ? 0 : Math.Round(yorumlar.Average(y => y.Rating), 1);

            return Ok(new YorumListesi(ortalama, yorumlar.Count, yorumlar));
        }

        // POST /api/books/5/reviews -> puan ve yorum kaydeder.
        // Kişinin bu kitaba zaten yorumu varsa günceller (her kişi bir kitaba bir kez yorum yapar).
        [HttpPost("books/{bookId:int}/reviews")]
        [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<ActionResult<YorumDto>> Save(int bookId, YorumIstegi istek)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId == null)
                return Unauthorized();

            if (!await _context.Books.AnyAsync(b => b.Id == bookId))
                return NotFound();

            var review = await _context.Reviews
                .FirstOrDefaultAsync(r => r.BookId == bookId && r.UserId == userId);

            if (review == null)
            {
                review = new Review { BookId = bookId, UserId = userId };
                _context.Reviews.Add(review);
            }

            review.Rating = istek.Rating;
            review.Comment = istek.Comment?.Trim() ?? "";

            await _context.SaveChangesAsync();

            var begeni = await _context.ReviewLikes.CountAsync(l => l.ReviewId == review.Id);
            var yanit = await _context.ReviewReplies.CountAsync(y => y.ReviewId == review.Id);

            return Ok(new YorumDto(review.Id, User.Identity?.Name ?? "",
                review.Rating, review.Comment, begeni, yanit));
        }

        // DELETE /api/reviews/12 -> yorumu siler. Sadece yorumun sahibi ya da admin silebilir.
        [HttpDelete("reviews/{id:int}")]
        [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Delete(int id)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId == null)
                return Unauthorized();

            var review = await _context.Reviews.FirstOrDefaultAsync(r => r.Id == id);
            if (review == null)
                return NotFound();

            if (review.UserId != userId && !User.IsInRole("Admin"))
                return Forbid(JwtBearerDefaults.AuthenticationScheme);

            // Yoruma bağlı beğeni ve yanıtlar veritabanı tarafından otomatik silinir
            _context.Reviews.Remove(review);
            await _context.SaveChangesAsync();

            return NoContent();
        }
    }

    // Tek bir yorum
    public record YorumDto(int Id, string UserName, int Rating, string Comment, int LikeCount, int ReplyCount);

    // Bir kitabın puan özeti ve yorumları
    public record YorumListesi(double AverageRating, int RatingCount, List<YorumDto> Reviews);

    // Yorum yazarken gönderilen bilgi
    public class YorumIstegi
    {
        [Range(1, 5)]
        public int Rating { get; set; }

        [MaxLength(2000)]
        public string? Comment { get; set; }
    }
}