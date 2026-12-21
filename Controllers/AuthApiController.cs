using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BookNest.Controllers.Api
{
    // Flutter uygulamasının giriş / kayıt API'si.
    // Webdeki aynı Identity tablolarını kullanır: webde açılan hesapla
    // mobilde, mobilde açılan hesapla webde giriş yapılabilir.
    [ApiController]
    [Route("api/auth")]
    public class AuthApiController : ControllerBase
    {
        private readonly UserManager<IdentityUser> _userManager;
        private readonly IConfiguration _config;

        public AuthApiController(UserManager<IdentityUser> userManager, IConfiguration config)
        {
            _userManager = userManager;
            _config = config;
        }

        // POST /api/auth/register -> yeni hesap açar (veritabanına yazar) ve token verir
        [HttpPost("register")]
        public async Task<ActionResult<GirisCevabi>> Register(KayitIstegi istek)
        {
            var user = new IdentityUser
            {
                UserName = istek.UserName.Trim(),
                Email = istek.Email.Trim()
            };

            // Şifre veritabanına düz değil, şifrelenmiş (hash) olarak kaydedilir
            var sonuc = await _userManager.CreateAsync(user, istek.Password);
            if (!sonuc.Succeeded)
            {
                return BadRequest(new { message = HataMesaji(sonuc) });
            }

            return Ok(await CevapYap(user));
        }

        // POST /api/auth/login -> e-posta veya kullanıcı adıyla giriş (webdeki gibi)
        [HttpPost("login")]
        public async Task<ActionResult<GirisCevabi>> Login(GirisIstegi istek)
        {
            var giris = istek.Login.Trim();
            var user = await _userManager.FindByEmailAsync(giris)
                       ?? await _userManager.FindByNameAsync(giris);

            if (user == null || !await _userManager.CheckPasswordAsync(user, istek.Password))
            {
                return Unauthorized(new { message = "Incorrect email/username or password." });
            }

            return Ok(await CevapYap(user));
        }

        // POST /api/auth/change-password -> giriş yapmış kullanıcının şifresini değiştirir.
        // Mevcut şifre yanlışsa 400 döner. Webdeki hesabın şifresi de değişmiş olur.
        [HttpPost("change-password")]
        [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> ChangePassword(SifreDegistirmeIstegi istek)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var user = userId == null ? null : await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                return Unauthorized(new { message = "Please log in again." });
            }

            var sonuc = await _userManager.ChangePasswordAsync(user, istek.CurrentPassword, istek.NewPassword);
            if (!sonuc.Succeeded)
            {
                if (sonuc.Errors.Any(e => e.Code == "PasswordMismatch"))
                {
                    return BadRequest(new { message = "Old password is incorrect." });
                }
                return BadRequest(new { message = HataMesaji(sonuc) });
            }

            return Ok(new { message = "Password updated." });
        }

        // Kullanıcı bilgisi + 7 gün geçerli giriş anahtarı (token)
        private async Task<GirisCevabi> CevapYap(IdentityUser user)
        {
            var roller = await _userManager.GetRolesAsync(user);

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.Id),
                new(ClaimTypes.Name, user.UserName ?? ""),
                new(ClaimTypes.Email, user.Email ?? "")
            };
            claims.AddRange(roller.Select(r => new Claim(ClaimTypes.Role, r)));

            var bitis = DateTime.UtcNow.AddDays(7);
            var anahtar = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));

            var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(claims),
                Issuer = _config["Jwt:Issuer"],
                Audience = _config["Jwt:Audience"],
                Expires = bitis,
                SigningCredentials = new SigningCredentials(anahtar, SecurityAlgorithms.HmacSha256)
            });

            return new GirisCevabi(token, bitis, user.UserName ?? "", user.Email ?? "",
                roller.Contains("Admin"));
        }

        private static string HataMesaji(IdentityResult sonuc)
        {
            if (sonuc.Errors.Any(e => e.Code == "DuplicateEmail"))
                return "This email is already registered. Please log in.";
            if (sonuc.Errors.Any(e => e.Code == "DuplicateUserName"))
                return "This username is already taken.";
            return string.Join(" ", sonuc.Errors.Select(e => e.Description));
        }
    }

    // Uygulamaya dönen bilgi (şifre asla geri gönderilmez)
    public record GirisCevabi(string Token, DateTime ExpiresAt, string UserName, string Email, bool IsAdmin);

    public class KayitIstegi
    {
        [Required, MaxLength(256)]
        public string UserName { get; set; } = "";

        [Required, EmailAddress]
        public string Email { get; set; } = "";

        [Required]
        public string Password { get; set; } = "";
    }

    public class SifreDegistirmeIstegi
    {
        [Required]
        public string CurrentPassword { get; set; } = "";

        [Required]
        public string NewPassword { get; set; } = "";
    }

    public class GirisIstegi
    {
        [Required]
        public string Login { get; set; } = "";   // e-posta veya kullanıcı adı

        [Required]
        public string Password { get; set; } = "";
    }
}