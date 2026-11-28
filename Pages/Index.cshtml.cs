using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using BookNest.Data;

namespace BookNest.Pages
{
    public class IndexModel : PageModel
    {
        private readonly AppDbContext _context;

        public IndexModel(AppDbContext context)
        {
            _context = context;
        }

        // Ana sayfada gösterilen listeler (mobil uygulamadakiyle aynı)
        public List<AnaSayfaListesi> Listeler { get; private set; } = new();

        public async Task OnGetAsync()
        {
            // Veritabanında olan kitaplara "detay" linki verebilmek için
            // başlık + yazar -> kitap Id eşleştirmesi
            var dbKitaplar = await _context.Books
                .AsNoTracking()
                .Select(b => new { b.Id, b.Title, b.Author })
                .ToListAsync();

            var idler = new Dictionary<string, int>();
            foreach (var b in dbKitaplar)
                idler.TryAdd(Anahtar(b.Title, b.Author), b.Id);

            Listeler = SabitListeler
                .Select(l => new AnaSayfaListesi(
                    l.Baslik,
                    l.Kitaplar
                        .Select(k => k with
                        {
                            Id = idler.TryGetValue(Anahtar(k.Baslik, k.Yazar), out var id) ? id : null
                        })
                        .ToList()))
                .ToList();
        }

        private static string Anahtar(string baslik, string yazar)
            => $"{baslik}|{yazar}".ToLowerInvariant();

        // Kapaklar: wwwroot/images/covers klasöründe (mobil uygulamadaki resimlerin aynısı)
        private static readonly List<AnaSayfaListesi> SabitListeler = new()
        {
            new("Booker Prize Shortlist 2026", new()
            {
                new("Black Bag", "Luke Kennard", "/images/covers/blackbag.jpg"),
                new("John of John", "Douglas Stuart", "/images/covers/johnofjohn.jpg"),
                new("May We Feed the King", "Rebecca Perry", "/images/covers/maywefeedtheking.jpg"),
                new("The Things We Never Say", "Elizabeth Strout", "/images/covers/strout.jpg"),
                new("The Disappearers", "Marlon James", "/images/covers/thedisappearers.jpeg"),
                new("The End of Everything", "M. John Harrison", "/images/covers/theendofeveything.jpg"),
            }),
            new("Service95 Book Club", new()
            {
                new("Lost Lambs", "Madeline Cash", "/images/covers/243808687.jpg"),
                new("Flesh", "David Szalay", "/images/covers/214152261.jpg"),
                new("Just Kids", "Patti Smith", "/images/covers/206318521.jpg"),
                new("Martyr!", "Kaveh Akbar", "/images/covers/139400713.jpg"),
                new("The Vanishing Half", "Brit Bennett", "/images/covers/51791252.jpg"),
                new("Pachinko", "Min Jin Lee", "/images/covers/34051011.jpg"),
                new("A Thousand Splendid Suns", "Khaled Hosseini", "/images/covers/128029.jpg"),
            }),
            new("Goth Classics", new()
            {
                new("Carmilla", "J. Sheridan Le Fanu", "/images/covers/48037.jpg"),
                new("The Castle of Otranto", "Horace Walpole", "/images/covers/12923.jpg"),
                new("The Monk", "Matthew Gregory Lewis", "/images/covers/93157.jpg"),
                new("Frankenstein", "Mary Shelley", "/images/covers/35031085.jpg"),
                new("Dracula", "Bram Stoker", "/images/covers/17245.jpg"),
                new("Wuthering Heights", "Emily Brontë", "/images/covers/32929156.jpg"),
                new("The Old English Baron", "Clara Reeve", "/images/covers/856279.jpg"),
                new("The Italian", "Ann Radcliffe", "/images/covers/93136.jpg"),
            }),
        };
    }

    // Id: kitap veritabanında varsa detay sayfasının numarası, yoksa null
    public record AnaSayfaKitabi(string Baslik, string Yazar, string Kapak, int? Id = null);

    public record AnaSayfaListesi(string Baslik, List<AnaSayfaKitabi> Kitaplar);
}