using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using CafeManagement.Application.DTOs;
using CafeManagement.Application.Services;
using System.Text.RegularExpressions;

namespace CafeManagement.Server.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin,Operator")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly ILogger<AuthController> _logger;

    public AuthController(IAuthService authService, ILogger<AuthController> logger)
    {
        _authService = authService;
        _logger = logger;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<UserLoginResponse>> Login([FromBody] UserLoginRequest request)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
            {
                return BadRequest(new UserLoginResponse
                {
                    Success = false,
                    Message = "Username and password are required"
                });
            }

            if (request.ClientId <= 0)
            {
                return BadRequest(new UserLoginResponse
                {
                    Success = false,
                    Message = "Valid client ID is required"
                });
            }

            var result = await _authService.AuthenticateUserAsync(request);

            if (result.Success)
            {
                AdminController.SetUnlockCommand(request.ClientId);
                _logger.LogInformation($"User {request.Username} logged in successfully");
                return Ok(result);
            }
            else
            {
                _logger.LogWarning($"Login failed for user {request.Username}: {result.Message}");
                return Unauthorized(result);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during login");
            return StatusCode(500, new UserLoginResponse
            {
                Success = false,
                Message = "An error occurred during login"
            });
        }
    }

    [HttpPost("staff-login")]
    [AllowAnonymous]
    public async Task<ActionResult<UserLoginResponseDto>> StaffLogin([FromBody] UserLoginDto request)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
                return BadRequest(new { message = "Username and password are required." });

            var response = await _authService.AuthenticateStaffAsync(request);
            if (response == null)
                return Unauthorized(new { message = "Invalid staff username or password." });

            return Ok(response);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during staff login for user {Username}", request.Username);
            return StatusCode(500, new { message = "Terjadi kesalahan pada server saat login petugas." });
        }
    }

    [HttpGet("staff-session")]
    public ActionResult GetStaffSession()
    {
        return Ok(new { username = User.Identity?.Name });
    }

    [HttpPost("users")]
    public async Task<ActionResult<UserDto>> CreateUser([FromBody] CreateUserRequest request)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
            {
                return BadRequest("Username and password are required");
            }

            if (request.Password.Length < 4)
            {
                return BadRequest("Password must be at least 4 characters long");
            }

            var phoneNumber = request.PhoneNumber?.Trim() ?? string.Empty;
            var phoneDigits = Regex.Replace(phoneNumber, "\\D", string.Empty);
            if (phoneDigits.Length is < 8 or > 15 || !Regex.IsMatch(phoneNumber, @"^\+?[0-9 ()-]+$"))
            {
                return BadRequest("Nomor telepon harus berisi 8-15 digit dan hanya menggunakan angka, spasi, tanda +, tanda kurung, atau tanda hubung.");
            }

            request.PhoneNumber = phoneNumber;

            var profession = request.Profession?.Trim();
            var education = request.Education?.Trim();
            var gender = request.Gender?.Trim();

            request.Profession = string.IsNullOrWhiteSpace(profession) ? null : (profession.Length > 100 ? profession[..100] : profession);
            request.Education = string.IsNullOrWhiteSpace(education) ? null : (education.Length > 50 ? education[..50] : education);
            request.Gender = string.IsNullOrWhiteSpace(gender) ? null : (gender.Length > 20 ? gender[..20] : gender);

            if (request.InitialMinutes < 0)
            {
                return BadRequest("Initial minutes cannot be negative");
            }

            var user = await _authService.CreateUserAsync(request);
            if (user == null)
            {
                return Conflict("Username already exists");
            }

            _logger.LogInformation($"Created new user: {user.Username}");
            return CreatedAtAction(nameof(GetUser), new { userId = user.Id }, user);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating user");
            return StatusCode(500, "An error occurred while creating the user");
        }
    }

    [HttpGet("users")]
    public async Task<ActionResult<IEnumerable<UserDto>>> GetUsers()
    {
        try
        {
            var users = await _authService.GetUsersAsync();
            return Ok(users);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving users");
            return StatusCode(500, "An error occurred while retrieving users");
        }
    }

    [HttpDelete("users/{userId:int}")]
    public async Task<IActionResult> DeleteUser(int userId)
    {
        try
        {
            var deleted = await _authService.DeleteUserAsync(userId);
            if (!deleted)
                return NotFound("Pengguna tidak ditemukan.");

            return NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (DbUpdateException ex)
        {
            _logger.LogWarning(ex, "Cannot delete user {UserId} because related records still exist", userId);
            return Conflict(new { message = "Pengguna masih terkait dengan pesanan dan tidak dapat dihapus." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting user {UserId}", userId);
            return StatusCode(500, "Gagal menghapus pengguna.");
        }
    }

    [HttpPost("users/{userId:int}/minutes")]
    public async Task<ActionResult<UserDto>> AdjustUserMinutes(
        int userId,
        [FromBody] AdjustUserMinutesRequest request)
    {
        try
        {
            var user = await _authService.AdjustUserMinutesAsync(userId, request.AdjustmentMinutes);
            if (user == null)
                return NotFound("Pengguna tidak ditemukan.");

            return Ok(user);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error adjusting available minutes for user {UserId}", userId);
            return StatusCode(500, "Gagal memperbarui saldo menit pengguna.");
        }
    }

    [HttpPut("users/{userId:int}/login-permission")]
    public async Task<ActionResult<UserDto>> SetUserLoginPermission(
        int userId,
        [FromBody] SetUserLoginPermissionRequest request)
    {
        try
        {
            var user = await _authService.SetUserLoginPermissionAsync(userId, request.IsActive);
            if (user == null)
                return NotFound("Pengguna tidak ditemukan.");

            return Ok(user);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error changing login permission for user {UserId}", userId);
            return StatusCode(500, "Gagal mengubah izin login pengguna.");
        }
    }

    [HttpPut("users/{userId:int}")]
    public async Task<ActionResult<UserDto>> UpdateUser(
        int userId,
        [FromBody] UpdateUserRequest request)
    {
        try
        {
            var user = await _authService.UpdateUserAsync(userId, request);
            if (user == null)
                return NotFound(new { message = "Pengguna tidak ditemukan." });

            return Ok(user);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating user {UserId}", userId);
            return StatusCode(500, new { message = "Gagal memperbarui data pengguna." });
        }
    }

    [HttpGet("users/{userId}")]
    public async Task<ActionResult<UserDto>> GetUser(int userId)
    {
        try
        {
            var user = await _authService.GetUserByIdAsync(userId);
            if (user == null)
            {
                return NotFound();
            }
            return Ok(user);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error retrieving user {userId}");
            return StatusCode(500, "An error occurred while retrieving the user");
        }
    }
}