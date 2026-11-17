
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using AgritechPortal.Models;
using AgritechPortal.Data;
using AgritechPortal.Services;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace AgritechPortal.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [AllowAnonymous]
    public class AuthController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly EmailService _emailService;

        public AuthController(
            AppDbContext context,
            EmailService emailService)
        {
            _context = context;
            _emailService = emailService;
        }

        // ===== PASSWORD HASHING =====
        private string HashPassword(string password)
        {
            using var sha256 = SHA256.Create();

            var bytes = sha256.ComputeHash(
                Encoding.UTF8.GetBytes(password)
            );

            return Convert.ToBase64String(bytes);
        }

        // ===== FULL NAME VALIDATION =====
        private bool IsValidFullName(string fullName)
        {
            if (string.IsNullOrWhiteSpace(fullName))
                return false;

            fullName = fullName.Trim();

            if (fullName.Length < 2 || fullName.Length > 100)
                return false;

            // Allow letters, spaces, hyphens and apostrophes.
            // Supports international characters.
            return Regex.IsMatch(
                fullName,
                @"\A[\p{L}\p{M}]+(?:[ '\u2019-][\p{L}\p{M}]+)*\z"
            );
        }

        // ===== REGISTER =====
        [HttpPost("register")]
        public async Task<IActionResult> Register(
            [FromBody] RegisterDto dto)
        {
            // Validate Full Name
            if (!IsValidFullName(dto.FullName))
            {
                return BadRequest(new
                {
                    message = "Invalid Full Name. Use only letters, spaces, hyphens and apostrophes. Name must be between 2 and 100 characters."
                });
            }

            // Validate Email
            if (string.IsNullOrWhiteSpace(dto.Email))
            {
                return BadRequest(new
                {
                    message = "Email address is required."
                });
            }

            string email = dto.Email.Trim();

            if (!Regex.IsMatch(
                email,
                @"\A[^\s@]+@[^\s@]+\.[^\s@]{2,}\z"))
            {
                return BadRequest(new
                {
                    message = "Please enter a valid email address."
                });
            }

            // Validate Password
            if (string.IsNullOrEmpty(dto.PasswordHash) ||
                dto.PasswordHash.Length < 6)
            {
                return BadRequest(new
                {
                    message = "Password must contain at least 6 characters."
                });
            }

            // Validate Role
            var allowedRoles = new[]
            {
                "Owner",
                "Manager",
                "Worker",
                "Agronomist",
                "Technician"
            };

            if (!allowedRoles.Contains(dto.Role))
            {
                return BadRequest(new
                {
                    message = "Invalid system role."
                });
            }

            // Check duplicate email
            if (await _context.Operators.AnyAsync(
                o => o.Email == email))
            {
                return BadRequest(new
                {
                    message = "Email already registered."
                });
            }

            // Save validated information to Neon
            var op = new Operator
            {
                FullName = dto.FullName.Trim(),
                Email = email,
                Phone = dto.Phone?.Trim() ?? "",
                Role = dto.Role,
                PasswordHash = HashPassword(dto.PasswordHash)
            };

            _context.Operators.Add(op);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Registration successful.",
                email = op.Email,
                role = op.Role,
                userId = op.Id
            });
        }

        // ===== LOGIN =====
        [HttpPost("login")]
        public async Task<IActionResult> Login(
            [FromBody] LoginDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Email) ||
                string.IsNullOrEmpty(dto.PasswordHash))
            {
                return BadRequest(new
                {
                    message = "Email and password are required."
                });
            }

            string email = dto.Email.Trim();

            var op = await _context.Operators
                .FirstOrDefaultAsync(o => o.Email == email);

            if (op == null)
            {
                return Unauthorized(new
                {
                    message = "Invalid credentials."
                });
            }

            var hash = HashPassword(dto.PasswordHash);

            if (op.PasswordHash != hash)
            {
                return Unauthorized(new
                {
                    message = "Invalid credentials."
                });
            }

            return Ok(new
            {
                message = "Login successful.",
                email = op.Email,
                role = op.Role,
                userId = op.Id
            });
        }

        // ===== FORGOT PASSWORD =====
        [HttpPost("forgot-password")]
        public async Task<IActionResult> ForgotPassword(
            [FromBody] ForgotDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Email))
            {
                return BadRequest(new
                {
                    message = "Recovery email is required."
                });
            }

            string email = dto.Email.Trim();

            var op = await _context.Operators
                .FirstOrDefaultAsync(o => o.Email == email);

            // Do not reveal whether an account exists
            return Ok(new
            {
                message = "If your email is registered, a reset link has been dispatched."
            });
        }
    }

    // ===== REGISTRATION DTO =====
    public class RegisterDto
    {
        public string FullName { get; set; } = string.Empty;

        public string Email { get; set; } = string.Empty;

        public string Phone { get; set; } = string.Empty;

        public string Role { get; set; } = string.Empty;

        public string PasswordHash { get; set; } = string.Empty;
    }

    // ===== LOGIN DTO =====
    public class LoginDto
    {
        public string Email { get; set; } = string.Empty;

        public string PasswordHash { get; set; } = string.Empty;
    }

    // ===== FORGOT PASSWORD DTO =====
    public class ForgotDto
    {
        public string Email { get; set; } = string.Empty;
    }
}
