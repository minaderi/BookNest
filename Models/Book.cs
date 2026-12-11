using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BookNest.Models
{
    public class Book
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; }

        [Required]
        [MaxLength(150)]
        public string Author { get; set; }

        public string Description { get; set; }

        public string CoverImageUrl { get; set; }

        public int PublishYear { get; set; }

        public int CategoryId { get; set; }
        public Category Category { get; set; }

        public ICollection<UserBook> UserBooks { get; set; }
        public ICollection<Review> Reviews { get; set; }

        // Sayfalarda gösterilecek kapak adresi (veritabanına kaydedilmez).
        // Google Books'un küçük ve köşesi kıvrık kapaklarını büyük ve düz hale getirir.
        [NotMapped]
        public string KapakUrl => KapakIyilestir(CoverImageUrl);

        public static string KapakIyilestir(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return "";

            if (url.Contains("books.google"))
            {
                url = url.Replace("&edge=curl", "").Replace("http://", "https://");
                if (!url.Contains("fife="))
                    url += "&fife=w600-h900"; // Google'dan büyük boy kapak iste
            }
            else if (url.Contains("covers.openlibrary.org"))
            {
                // Open Library: küçük/orta boy yerine büyük boy
                url = url.Replace("-S.jpg", "-L.jpg").Replace("-M.jpg", "-L.jpg");
            }

            return url;
        }
    }
}