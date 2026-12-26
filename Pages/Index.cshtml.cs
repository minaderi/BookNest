using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using BookNest.Data;
using BookNest.Services;

namespace BookNest.Pages
{
    public class IndexModel : PageModel
    {
        private readonly AppDbContext _context;
        private readonly GoogleBooksService _googleBooks;

        // Bulunan kapak adresleri uygulama açık kaldığı sürece burada tutulur
        private static readonly ConcurrentDictionary<string, KapakKaydi> KapakOnbellegi = new();

        public IndexModel(AppDbContext context, GoogleBooksService googleBooks)
        {
            _context = context;
            _googleBooks = googleBooks;
        }

        // Ana sayfada gösterilen listeler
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

            // Kapağı olmayan kitapların kapaklarını Google Books'tan bul
            await KapaklariTamamlaAsync();

            Listeler = SabitListeler
                .Select(l => new AnaSayfaListesi(
                    l.Baslik,
                    l.Kitaplar
                        .Select(k => k with
                        {
                            Id = idler.TryGetValue(Anahtar(k.Baslik, k.Yazar), out var id) ? id : null,
                            Kapak = KapakBul(k)
                        })
                        .ToList()))
                .ToList();
        }

        private static string Anahtar(string baslik, string yazar)
            => $"{baslik}|{yazar}".ToLowerInvariant();

        // Kitabın kapağı kodda yazılıysa onu, yoksa bulunmuş olanı, o da yoksa "" döner
        private static string KapakBul(AnaSayfaKitabi k)
        {
            if (!string.IsNullOrEmpty(k.Kapak)) return k.Kapak;
            if (KapakOnbellegi.TryGetValue(Anahtar(k.Baslik, k.Yazar), out var kayit))
                return kayit.Url;
            return "";
        }

        private async Task KapaklariTamamlaAsync()
        {
            var eksikler = SabitListeler
                .SelectMany(l => l.Kitaplar)
                .Where(k => string.IsNullOrEmpty(k.Kapak))
                .GroupBy(k => Anahtar(k.Baslik, k.Yazar))
                .Select(g => g.First())
                .Where(k => !OnbellekGecerli(Anahtar(k.Baslik, k.Yazar)))
                .ToList();

            if (eksikler.Count == 0) return;

            // En fazla 25 saniye bekle, aynı anda en fazla 6 arama yap
            using var iptal = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            using var kapi = new SemaphoreSlim(6);

            async Task Isle(AnaSayfaKitabi k)
            {
                try { await kapi.WaitAsync(iptal.Token); }
                catch (OperationCanceledException) { return; }

                try
                {
                    var url = await _googleBooks.FindCoverAsync(k.Baslik, k.Yazar, iptal.Token);
                    var bitis = string.IsNullOrEmpty(url) ? DateTime.UtcNow.AddMinutes(10) : DateTime.MaxValue;
                    KapakOnbellegi[Anahtar(k.Baslik, k.Yazar)] = new KapakKaydi(url, bitis);
                }
                catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException)
                {
                    // Bu sefer bulunamadı, kayıt tutmuyoruz: bir sonraki açılışta tekrar denenir
                }
                finally
                {
                    kapi.Release();
                }
            }

            await Task.WhenAll(eksikler.Select(Isle));
        }

        private static bool OnbellekGecerli(string anahtar)
            => KapakOnbellegi.TryGetValue(anahtar, out var kayit) && kayit.Bitis > DateTime.UtcNow;

        // Kapağı kodda yazılmayan kitap (kapak Google Books'tan bulunur)
        private static AnaSayfaKitabi K(string baslik, string yazar) => new(baslik, yazar, "");

        // Yerel kapaklar: wwwroot/images/covers klasöründe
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

            new("Booker Prize 2026 Longlist", new()
            {
                K("The Shadow of the Object", "Chloe Aridjis"),
                K("Switzy", "Emma Cline"),
                K("Helen of Nowhere", "Makenna Goodman"),
                new("The End of Everything", "M. John Harrison", "/images/covers/theendofeveything.jpg"),
                new("The Disappearers", "Marlon James", "/images/covers/thedisappearers.jpeg"),
                new("Black Bag", "Luke Kennard", "/images/covers/blackbag.jpg"),
                K("The Renovation", "Kenan Orhan"),
                new("May We Feed the King", "Rebecca Perry", "/images/covers/maywefeedtheking.jpg"),
                K("The Palm House", "Gwendoline Riley"),
                new("The Things We Never Say", "Elizabeth Strout", "/images/covers/strout.jpg"),
                new("John of John", "Douglas Stuart", "/images/covers/johnofjohn.jpg"),
                K("All Them Dogs", "Djamel White"),
                K("The Vivisectors", "Missouri Williams"),
            }),

            new("Best Books of the 20th Century", new()
            {
                K("Ulysses", "James Joyce"),
                K("In Search of Lost Time", "Marcel Proust"),
                K("To the Lighthouse", "Virginia Woolf"),
                K("The Sound and the Fury", "William Faulkner"),
                K("The Trial", "Franz Kafka"),
                K("The Magic Mountain", "Thomas Mann"),
                K("The Man Without Qualities", "Robert Musil"),
                K("One Hundred Years of Solitude", "Gabriel García Márquez"),
                K("Ficciones", "Jorge Luis Borges"),
                K("The Master and Margarita", "Mikhail Bulgakov"),
                K("If on a Winter's Night a Traveler", "Italo Calvino"),
                K("The Name of the Rose", "Umberto Eco"),
                K("Midnight's Children", "Salman Rushdie"),
                K("1984", "George Orwell"),
                K("Brave New World", "Aldous Huxley"),
                K("Slaughterhouse-Five", "Kurt Vonnegut"),
                K("Catch-22", "Joseph Heller"),
                K("Lord of the Flies", "William Golding"),
                K("The Great Gatsby", "F. Scott Fitzgerald"),
                K("The Grapes of Wrath", "John Steinbeck"),
                K("Beloved", "Toni Morrison"),
                K("To Kill a Mockingbird", "Harper Lee"),
                K("Lolita", "Vladimir Nabokov"),
                K("The Stranger", "Albert Camus"),
                K("Molloy", "Samuel Beckett"),
            }),

            new("Summer Books", new()
            {
                K("Bonjour Tristesse", "Françoise Sagan"),
                K("The Talented Mr. Ripley", "Patricia Highsmith"),
                K("The English Patient", "Michael Ondaatje"),
                K("My Brilliant Friend", "Elena Ferrante"),
                K("Olive Kitteridge", "Elizabeth Strout"),
                K("Normal People", "Sally Rooney"),
                K("Outline", "Rachel Cusk"),
                K("My Year of Rest and Relaxation", "Ottessa Moshfegh"),
                K("Earthlings", "Madeline Cash"),
                K("Hot Milk", "Deborah Levy"),
                K("Call Me by Your Name", "André Aciman"),
                K("Girl, Woman, Other", "Bernardine Evaristo"),
                K("Dandelion Wine", "Ray Bradbury"),
                K("A Visit from the Goon Squad", "Jennifer Egan"),
                K("Kitchen", "Banana Yoshimoto"),
                K("The Summer Book", "Tove Jansson"),
                K("All Fours", "Miranda July"),
                K("On Earth We're Briefly Gorgeous", "Ocean Vuong"),
                K("Interpreter of Maladies", "Jhumpa Lahiri"),
                K("The Memory Police", "Yoko Ogawa"),
                K("Can't and Won't", "Lydia Davis"),
                K("The Hour of the Star", "Clarice Lispector"),
                K("Her Body and Other Parties", "Carmen Maria Machado"),
                K("Exciting Times", "Naoise Dolan"),
                new("The Vanishing Half", "Brit Bennett", "/images/covers/51791252.jpg"),
                K("The Remains of the Day", "Kazuo Ishiguro"),
                K("Autobiography of Red", "Anne Carson"),
                K("Brooklyn", "Colm Tóibín"),
                K("The Lover", "Marguerite Duras"),
                K("The Vegetarian", "Han Kang"),
            }),

            new("World Classics", new()
            {
                K("The Iliad", "Homer"),
                K("Oedipus Rex", "Sophocles"),
                K("The Divine Comedy", "Dante Alighieri"),
                K("Hamlet", "William Shakespeare"),
                K("Don Quixote", "Miguel de Cervantes"),
                K("Pride and Prejudice", "Jane Austen"),
                new("Frankenstein", "Mary Shelley", "/images/covers/35031085.jpg"),
                new("Wuthering Heights", "Emily Brontë", "/images/covers/32929156.jpg"),
                K("Moby-Dick", "Herman Melville"),
                K("Madame Bovary", "Gustave Flaubert"),
                K("Crime and Punishment", "Fyodor Dostoevsky"),
                K("The Brothers Karamazov", "Fyodor Dostoevsky"),
                K("Anna Karenina", "Leo Tolstoy"),
                K("War and Peace", "Leo Tolstoy"),
                K("Great Expectations", "Charles Dickens"),
                K("Les Misérables", "Victor Hugo"),
                K("Selected Stories", "Anton Chekhov"),
                K("Fathers and Sons", "Ivan Turgenev"),
                K("Dead Souls", "Nikolai Gogol"),
                K("The Picture of Dorian Gray", "Oscar Wilde"),
                new("Dracula", "Bram Stoker", "/images/covers/17245.jpg"),
                K("The Metamorphosis", "Franz Kafka"),
                K("In Search of Lost Time", "Marcel Proust"),
                K("Ulysses", "James Joyce"),
                K("Mrs Dalloway", "Virginia Woolf"),
                K("The Magic Mountain", "Thomas Mann"),
                K("The Great Gatsby", "F. Scott Fitzgerald"),
                K("The Sound and the Fury", "William Faulkner"),
                K("Brave New World", "Aldous Huxley"),
                K("The Grapes of Wrath", "John Steinbeck"),
                K("The Stranger", "Albert Camus"),
                K("Nineteen Eighty-Four", "George Orwell"),
                K("The Master and Margarita", "Mikhail Bulgakov"),
                K("Ficciones", "Jorge Luis Borges"),
                K("Waiting for Godot", "Samuel Beckett"),
                K("The Catcher in the Rye", "J. D. Salinger"),
                K("Lolita", "Vladimir Nabokov"),
                K("To Kill a Mockingbird", "Harper Lee"),
                K("Catch-22", "Joseph Heller"),
                K("One Hundred Years of Solitude", "Gabriel García Márquez"),
                K("Slaughterhouse-Five", "Kurt Vonnegut"),
                K("Invisible Cities", "Italo Calvino"),
                K("The Name of the Rose", "Umberto Eco"),
                K("Beloved", "Toni Morrison"),
                K("The Remains of the Day", "Kazuo Ishiguro"),
                K("Kafka on the Shore", "Haruki Murakami"),
                K("The Hour of the Star", "Clarice Lispector"),
                K("Midnight's Children", "Salman Rushdie"),
                K("Things Fall Apart", "Chinua Achebe"),
                K("The Handmaid's Tale", "Margaret Atwood"),
            }),

            new("Türkiye Edebiyatından Seçkiler", new()
            {
                K("Aşk-ı Memnu", "Halit Ziya Uşaklıgil"),
                K("Yaban", "Yakup Kadri Karaosmanoğlu"),
                K("Alemdağ'da Var Bir Yılan", "Sait Faik Abasıyanık"),
                K("Saatleri Ayarlama Enstitüsü", "Ahmet Hamdi Tanpınar"),
                K("Kürk Mantolu Madonna", "Sabahattin Ali"),
                K("İnce Memed", "Yaşar Kemal"),
                K("Aylak Adam", "Yusuf Atılgan"),
                K("Anayurt Oteli", "Yusuf Atılgan"),
                K("Tutunamayanlar", "Oğuz Atay"),
                K("Ölmeye Yatmak", "Adalet Ağaoğlu"),
                K("Tuhaf Bir Kadın", "Leylâ Erbil"),
                K("Yenişehir'de Bir Öğle Vakti", "Sevgi Soysal"),
                K("Parasız Yatılı", "Füruzan"),
                K("Gece", "Bilge Karasu"),
                K("Çocukluğun Soğuk Geceleri", "Tezer Özlü"),
                K("Yürekte Bukağı", "Tomris Uyar"),
                K("Sevgili Arsız Ölüm", "Latife Tekin"),
                K("Puslu Kıtalar Atlası", "İhsan Oktay Anar"),
                K("Benim Adım Kırmızı", "Orhan Pamuk"),
                K("Lal Masallar", "Murathan Mungan"),
                K("Yere Düşen Dualar", "Sema Kaygusuz"),
            }),
        };

        private record KapakKaydi(string Url, DateTime Bitis);
    }

    // Id: kitap veritabanında varsa detay sayfasının numarası, yoksa null
    // Kapak: boşsa Google Books'tan bulunur
    public record AnaSayfaKitabi(string Baslik, string Yazar, string Kapak, int? Id = null);

    public record AnaSayfaListesi(string Baslik, List<AnaSayfaKitabi> Kitaplar);
}