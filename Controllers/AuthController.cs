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

        // =====================================================
        // REGEX VALIDATION PATTERNS
        // =====================================================

        // Only @agriai.internal email addresses are permitted.
        // Supports appropriate email characters in the local part.

        private static readonly Regex EmailRegex = new Regex(
            @"\A(?=.{1,64}@)[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+(?:\.[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+)*@agriai\.internal\z",
            RegexOptions.Compiled |
            RegexOptions.IgnoreCase |
            RegexOptions.CultureInvariant
        );

        // South African mobile number:
        // Exactly 10 digits.
        // Must start with 06, 07 or 08.

        private static readonly Regex PhoneRegex = new Regex(
            @"\A0[6-8][0-9]{8}\z",
            RegexOptions.Compiled |
            RegexOptions.CultureInvariant
        );


        // =====================================================
        // PASSWORD HASHING
        // =====================================================

        private string HashPassword(string password)
        {
            using var sha256 = SHA256.Create();

            var bytes = sha256.ComputeHash(
                Encoding.UTF8.GetBytes(password)
            );

            return Convert.ToBase64String(bytes);
        }


        // =====================================================
        // FULL NAME VALIDATION
        // =====================================================

        private bool IsValidFullName(string? fullName)
        {
            if (string.IsNullOrWhiteSpace(fullName))
                return false;

            fullName = fullName.Trim();

            if (fullName.Length < 2 ||
                fullName.Length > 100)
            {
                return false;
            }

            return Regex.IsMatch(
                fullName,
                @"\A[\p{L}\p{M}]+(?:[ '\u2019-][\p{L}\p{M}]+)*\z"
            );
        }


        // =====================================================
        // EMAIL VALIDATION
        // =====================================================

        private bool IsValidEmail(string? email)
        {
            if (string.IsNullOrWhiteSpace(email))
                return false;

            email = email.Trim();

            if (email.Length > 254)
                return false;

            return EmailRegex.IsMatch(email);
        }


        // =====================================================
        // SOUTH AFRICAN PHONE VALIDATION
        // =====================================================

        private bool IsValidPhone(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone))
                return false;

            return PhoneRegex.IsMatch(phone);
        }


        // =====================================================
        // REGISTER
        // =====================================================

        [HttpPost("register")]
        public async Task<IActionResult> Register(
            [FromBody] RegisterDto dto)
        {
            if (dto == null)
            {
                return BadRequest(new
                {
                    message = "Invalid registration request."
                });
            }

            // -------------------------------------------------
            // FULL NAME VALIDATION
            // -------------------------------------------------

            if (!IsValidFullName(dto.FullName))
            {
                return BadRequest(new
                {
                    message = "Invalid Full Name. Use only letters, spaces, hyphens and apostrophes. Name must be between 2 and 100 characters."
                });
            }


            // -------------------------------------------------
            // EMAIL VALIDATION
            // -------------------------------------------------

            if (string.IsNullOrWhiteSpace(dto.Email))
            {
                return BadRequest(new
                {
                    message = "Email address is required."
                });
            }

            string email = dto.Email.Trim().ToLowerInvariant();

            if (!IsValidEmail(email))
            {
                return BadRequest(new
                {
                    message = "Invalid email address. Your email must end with @agriai.internal."
                });
            }


            // -------------------------------------------------
            // PHONE VALIDATION
            // -------------------------------------------------

            if (!IsValidPhone(dto.Phone))
            {
                return BadRequest(new
                {
                    message = "Invalid South African mobile number. Enter exactly 10 digits, starting with 06, 07 or 08. Only numbers are allowed."
                });
            }


            // -------------------------------------------------
            // PASSWORD VALIDATION
            // -------------------------------------------------

            if (string.IsNullOrEmpty(dto.PasswordHash) ||
                dto.PasswordHash.Length < 6)
            {
                return BadRequest(new
                {
                    message = "Password must contain at least 6 characters."
                });
            }


            // -------------------------------------------------
            // ROLE VALIDATION
            // -------------------------------------------------

            var allowedRoles = new[]
            {
                "Owner",
                "Manager",
                "Worker",
                "Agronomist",
                "Technician"
            };

            string role = dto.Role?.Trim() ?? "";

            if (!allowedRoles.Contains(role))
            {
                return BadRequest(new
                {
                    message = "Invalid system role."
                });
            }


            // -------------------------------------------------
            // DUPLICATE EMAIL CHECK
            // -------------------------------------------------

            if (await _context.Operators.AnyAsync(
                o => o.Email == email))
            {
                return BadRequest(new
                {
                    message = "Email already registered."
                });
            }


            // -------------------------------------------------
            // CREATE OPERATOR
            // -------------------------------------------------

            var op = new Operator
            {
                FullName = dto.FullName.Trim(),

                Email = email,

                Phone = dto.Phone,

                Role = role,

                PasswordHash = HashPassword(dto.PasswordHash)
            };


            // -------------------------------------------------
            // SAVE TO DATABASE
            // -------------------------------------------------

            _context.Operators.Add(op);

            await _context.SaveChangesAsync();


            // -------------------------------------------------
            // REGISTRATION RESPONSE
            // -------------------------------------------------

            return Ok(new
            {
                message = "Registration successful.",

                email = op.Email,

                role = op.Role,

                userId = op.Id
            });
        }


        // =====================================================
        // LOGIN
        // =====================================================

        [HttpPost("login")]
        public async Task<IActionResult> Login(
            [FromBody] LoginDto dto)
        {
            if (dto == null)
            {
                return BadRequest(new
                {
                    message = "Invalid login request."
                });
            }


            // -------------------------------------------------
            // REQUIRED FIELDS
            // -------------------------------------------------

            if (string.IsNullOrWhiteSpace(dto.Email) ||
                string.IsNullOrEmpty(dto.PasswordHash))
            {
                return BadRequest(new
                {
                    message = "Email and password are required."
                });
            }


            // -------------------------------------------------
            // EMAIL VALIDATION
            // -------------------------------------------------

            string email = dto.Email.Trim().ToLowerInvariant();

            if (!IsValidEmail(email))
            {
                return BadRequest(new
                {
                    message = "Invalid email address. Your email must end with @agriai.internal."
                });
            }


            // -------------------------------------------------
            // FIND OPERATOR
            // -------------------------------------------------

            var op = await _context.Operators
                .FirstOrDefaultAsync(o => o.Email == email);

            if (op == null)
            {
                return Unauthorized(new
                {
                    message = "Invalid credentials."
                });
            }


            // -------------------------------------------------
            // PASSWORD VERIFICATION
            // -------------------------------------------------

            var hash = HashPassword(dto.PasswordHash);

            if (op.PasswordHash != hash)
            {
                return Unauthorized(new
                {
                    message = "Invalid credentials."
                });
            }


            // -------------------------------------------------
            // LOGIN RESPONSE
            // -------------------------------------------------

            return Ok(new
            {
                message = "Login successful.",

                email = op.Email,

                role = op.Role,

                userId = op.Id
            });
        }


        // =====================================================
        // FORGOT PASSWORD
        // =====================================================

        [HttpPost("forgot-password")]
        public async Task<IActionResult> ForgotPassword(
            [FromBody] ForgotDto dto)
        {
            if (dto == null)
            {
                return BadRequest(new
                {
                    message = "Invalid password recovery request."
                });
            }


            // -------------------------------------------------
            // REQUIRED EMAIL
            // -------------------------------------------------

            if (string.IsNullOrWhiteSpace(dto.Email))
            {
                return BadRequest(new
                {
                    message = "Recovery email is required."
                });
            }


            // -------------------------------------------------
            // EMAIL VALIDATION
            // -------------------------------------------------

            string email = dto.Email.Trim().ToLowerInvariant();

            if (!IsValidEmail(email))
            {
                return BadRequest(new
                {
                    message = "Invalid recovery email. Use your @agriai.internal email address."
                });
            }


            // -------------------------------------------------
            // FIND OPERATOR
            // -------------------------------------------------

            var op = await _context.Operators
                .FirstOrDefaultAsync(o => o.Email == email);


            // -------------------------------------------------
            // GENERIC RESPONSE
            // -------------------------------------------------

            // Preserve account-existence privacy.
            // The original implementation does not yet
            // generate tokens or dispatch reset emails.

            return Ok(new
            {
                message = "If your email is registered, a reset link has been dispatched."
            });
        }
    }


    // =========================================================
    // REGISTRATION DTO
    // =========================================================

    public class RegisterDto
    {
        public string FullName { get; set; } = string.Empty;

        public string Email { get; set; } = string.Empty;

        public string Phone { get; set; } = string.Empty;

        public string Role { get; set; } = string.Empty;

        public string PasswordHash { get; set; } = string.Empty;
    }


    // =========================================================
    // LOGIN DTO
    // =========================================================

    public class LoginDto
    {
        public string Email { get; set; } = string.Empty;

        public string PasswordHash { get; set; } = string.Empty;
    }


    // =========================================================
    // FORGOT PASSWORD DTO
    // =========================================================

    public class ForgotDto
    {
        public string Email { get; set; } = string.Empty;
    }
}
