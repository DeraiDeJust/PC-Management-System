using CafeManagement.Application.DTOs;
using CafeManagement.Core.Entities;
using CafeManagement.Core.Enums;
using CafeManagement.Core.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Cryptography.KeyDerivation;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace CafeManagement.Application.Services;

public class AuthService : IAuthService
{
    private readonly IApplicationDbContext _context;
    private readonly ILogger<AuthService> _logger;
    private readonly ITimeAllowancePolicyService _timePolicy;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;

    public AuthService(
        IApplicationDbContext context,
        ILogger<AuthService> logger,
        ITimeAllowancePolicyService timePolicy,
        IJwtTokenGenerator jwtTokenGenerator)
    {
        _context = context;
        _logger = logger;
        _timePolicy = timePolicy;
        _jwtTokenGenerator = jwtTokenGenerator;
    }

    public async Task<UserLoginResponseDto?> AuthenticateStaffAsync(UserLoginDto request)
    {
        var username = request.Username.Trim();
        var user = await _context.Users.FirstOrDefaultAsync(candidate =>
            candidate.Username.ToLower() == username.ToLower() &&
            candidate.IsActive && candidate.Role != UserRole.Customer);

        if (user == null || !VerifyStaffPassword(user, request.Password, user.PasswordHash))
            return null;

        var now = DateTime.UtcNow;
        user.LastLoginTime = now;
        user.UpdatedAt = now;
        await _context.SaveChangesAsync();

        return new UserLoginResponseDto
        {
            Token = _jwtTokenGenerator.GenerateToken(user),
            User = MapToUserDto(user),
            ExpiresAt = now.AddHours(24)
        };
    }

    public async Task<UserLoginResponse> AuthenticateUserAsync(UserLoginRequest request)
    {
        try
        {
            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.Username.ToLower() == request.Username.ToLower());

            if (user == null || !VerifyPassword(request.Password, user.PasswordHash))
            {
                return new UserLoginResponse
                {
                    Success = false,
                    Message = "Username atau kata sandi tidak valid."
                };
            }

            if (!user.IsActive)
            {
                return new UserLoginResponse
                {
                    Success = false,
                    Message = "Akun ini sedang dinonaktifkan oleh administrator."
                };
            }

            var dailyLimitMinutes = (await _timePolicy.GetAsync()).DailyLimitMinutes;
            UserTimeTrackingService.EnsureDailyAllowance(user, UserTimeTrackingService.GetWibNow(), dailyLimitMinutes);

            var now = DateTime.UtcNow;

            // 1. Periksa sesi aktif yang sudah ada untuk pengguna ini
            var existingUserSessions = await _context.Sessions
                .Where(s => s.UserId == user.Id && s.Status == SessionStatus.Active)
                .ToListAsync();

            Session? resumableSession = null;

            foreach (var s in existingUserSessions)
            {
                var scheduledEnd = s.StartTime.AddMinutes(s.DurationMinutes);
                var isExpired = scheduledEnd <= now;
                if (isExpired)
                {
                    // Sesi lama sudah kadaluarsa (waktu habis) -> selesaikan secara otomatis
                    s.Status = SessionStatus.Completed;
                    s.EndTime = scheduledEnd < now ? scheduledEnd : now;
                    UserTimeTrackingService.ApplySessionUsage(user, s.StartTime, s.EndTime.Value, dailyLimitMinutes, s.DurationMinutes);
                    _logger.LogInformation($"Sesi kadaluarsa {s.Id} untuk pengguna {user.Username} diselesaikan otomatis.");
                }
                else if (s.ClientId == request.ClientId)
                {
                    // Pengguna login kembali di komputer yang sama dan sesinya masih aktif memiliki sisa waktu
                    resumableSession = s;
                }
                else
                {
                    // Masih ada sesi yang berjalan di komputer lain
                    return new UserLoginResponse
                    {
                        Success = false,
                        Message = "Pengguna masih memiliki sesi aktif di komputer lain."
                    };
                }
            }

            // 2. Bersihkan sesi lama yang masih menggantung pada komputer client ini dari pengguna lain
            var clientStaleSessions = await _context.Sessions
                .Where(s => s.ClientId == request.ClientId && s.Status == SessionStatus.Active && s.UserId != user.Id)
                .ToListAsync();

            foreach (var stale in clientStaleSessions)
            {
                stale.Status = SessionStatus.Completed;
                stale.EndTime = now;
                _logger.LogInformation($"Sesi pengguna sebelumnya {stale.Id} di client {request.ClientId} diselesaikan otomatis.");
            }

            // 3. Jika pengguna melanjutkan sesi aktif yang masih memiliki sisa waktu di komputer ini:
            if (resumableSession != null)
            {
                user.LastLoginTime = now;
                var currentClient = await _context.Clients.FirstOrDefaultAsync(c => c.Id == request.ClientId);
                if (currentClient != null)
                {
                    currentClient.Status = ClientStatus.InSession;
                    currentClient.CurrentSessionId = resumableSession.Id;
                    currentClient.LastSeen = now;
                }
                await _context.SaveChangesAsync();

                _logger.LogInformation($"Melanjutkan sesi aktif {resumableSession.Id} untuk {user.Username} di client {request.ClientId}");

                return new UserLoginResponse
                {
                    Success = true,
                    Message = "Melanjutkan sesi aktif",
                    User = MapToUserDto(user),
                    Session = MapToSessionDto(resumableSession)
                };
            }

            // 4. Jika memulai sesi baru: periksa apakah pengguna memiliki kuota waktu
            if (user.AvailableMinutes <= 0)
            {
                return new UserLoginResponse
                {
                    Success = false,
                    Message = "Sisa kuota waktu Anda hari ini telah habis (0 menit). Silakan hubungi petugas perpustakaan."
                };
            }

            // Buat sesi baru dengan jatah menit yang tersedia
            var session = new Session
            {
                ClientId = request.ClientId,
                UserId = user.Id,
                StartTime = now,
                Status = SessionStatus.Active,
                DurationMinutes = user.AvailableMinutes,
            };

            _context.Sessions.Add(session);
            user.LastLoginTime = now;
            await _context.SaveChangesAsync();

            // Perbarui status client di database setelah session.Id terbentuk dari database
            var client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == request.ClientId);
            if (client != null)
            {
                client.Status = ClientStatus.InSession;
                client.CurrentSessionId = session.Id;
                client.LastSeen = now;
                await _context.SaveChangesAsync();
            }

            _logger.LogInformation($"Pengguna {user.Username} berhasil login di client {request.ClientId}, sesi baru {session.Id}");

            return new UserLoginResponse
            {
                Success = true,
                Message = "Login berhasil",
                User = MapToUserDto(user),
                Session = MapToSessionDto(session)
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during user authentication");
            return new UserLoginResponse
            {
                Success = false,
                Message = "Terjadi kesalahan pada server saat login."
            };
        }
    }

    public async Task<UserDto?> CreateUserAsync(CreateUserRequest request)
    {
        try
        {
            // Check if username already exists
            if (await _context.Users.AnyAsync(u => u.Username.ToLower() == request.Username.ToLower()))
            {
                return null;
            }

            var dailyLimitMinutes = (await _timePolicy.GetAsync()).DailyLimitMinutes;
            var initialMinutes = request.InitialMinutes > 0 ? request.InitialMinutes : dailyLimitMinutes;
            var nowWib = UserTimeTrackingService.GetWibNow();

            var user = new User
            {
                Username = request.Username,
                PasswordHash = HashPassword(request.Password),
                PlainPassword = request.Password,
                PhoneNumber = request.PhoneNumber.Trim(),
                Profession = string.IsNullOrWhiteSpace(request.Profession) ? null : request.Profession.Trim(),
                Education = string.IsNullOrWhiteSpace(request.Education) ? null : request.Education.Trim(),
                Gender = string.IsNullOrWhiteSpace(request.Gender) ? null : request.Gender.Trim(),
                Role = UserRole.Customer,
                AvailableMinutes = initialMinutes,
                LastDailyResetDate = nowWib.Date,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            _logger.LogInformation($"Created new user: {user.Username} with {user.AvailableMinutes} available minutes");
            return MapToUserDto(user);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating user");
            return null;
        }
    }

    public async Task<IEnumerable<UserDto>> GetUsersAsync()
    {
        var users = await _context.Users
            .Where(u => u.Role == UserRole.Customer)
            .OrderByDescending(u => u.LastLoginTime)
            .ToListAsync();

        var dailyLimitMinutes = (await _timePolicy.GetAsync()).DailyLimitMinutes;
        var nowWib = UserTimeTrackingService.GetWibNow();
        var hasChanges = false;
        foreach (var user in users)
        {
            if (user.LastDailyResetDate == null || user.LastDailyResetDate.Value.Date != nowWib.Date)
            {
                UserTimeTrackingService.EnsureDailyAllowance(user, nowWib, dailyLimitMinutes);
                hasChanges = true;
            }
        }
        if (hasChanges)
        {
            await _context.SaveChangesAsync();
        }

        return users.Select(MapToUserDto);
    }

    public async Task<UserDto?> GetUserByIdAsync(int userId)
    {
        var user = await _context.Users.FindAsync(userId);
        return user != null ? MapToUserDto(user) : null;
    }

    public async Task<UserDto?> AdjustUserMinutesAsync(int userId, int adjustmentMinutes)
    {
        if (adjustmentMinutes == 0)
            throw new ArgumentOutOfRangeException(nameof(adjustmentMinutes), "Penyesuaian menit tidak boleh nol.");

        var user = await _context.Users.FirstOrDefaultAsync(u =>
            u.Id == userId && u.Role == UserRole.Customer);
        if (user == null)
            return null;

        var dailyLimitMinutes = (await _timePolicy.GetAsync()).DailyLimitMinutes;
        UserTimeTrackingService.EnsureDailyAllowance(user, UserTimeTrackingService.GetWibNow(), dailyLimitMinutes);
        var adjustedMinutes = Math.Clamp((long)user.AvailableMinutes + adjustmentMinutes, 0, (long)int.MaxValue);

        var previousMinutes = user.AvailableMinutes;
        user.AvailableMinutes = (int)adjustedMinutes;
        user.UpdatedAt = DateTime.UtcNow;
        _context.TimeAdjustmentLogs.Add(new TimeAdjustmentLog
        {
            UserId = user.Id,
            Username = user.Username,
            PreviousMinutes = previousMinutes,
            AdjustmentMinutes = adjustmentMinutes,
            NewMinutes = user.AvailableMinutes,
            Source = "Admin dashboard",
            Timestamp = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        return MapToUserDto(user);
    }

    public async Task<UserDto?> SetUserLoginPermissionAsync(int userId, bool isActive)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u =>
            u.Id == userId && u.Role == UserRole.Customer);
        if (user == null)
            return null;

        if (!isActive && user.IsActive)
        {
            var hasActiveSession = await _context.Sessions.AnyAsync(session =>
                session.UserId == userId && session.Status == SessionStatus.Active);
            if (hasActiveSession)
                throw new InvalidOperationException("Akun masih memiliki sesi berjalan. Akhiri sesi sebelum menonaktifkan login.");
        }

        user.IsActive = isActive;
        user.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        _logger.LogInformation("Login permission for user {UserId} set to {IsActive}", userId, isActive);
        return MapToUserDto(user);
    }

    public async Task<bool> DeleteUserAsync(int userId)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u =>
            u.Id == userId && u.Role == UserRole.Customer);
        if (user == null)
            return false;

        var hasActiveSession = await _context.Sessions.AnyAsync(session =>
            session.UserId == userId && session.Status == SessionStatus.Active);
        if (hasActiveSession)
            throw new InvalidOperationException("Akun masih memiliki sesi berjalan. Akhiri sesi sebelum menghapus pengguna.");

        _context.Users.Remove(user);
        await _context.SaveChangesAsync();

        _logger.LogInformation("Deleted user {UserId} ({Username})", user.Id, user.Username);
        return true;
    }

    public async Task<UserDto?> UpdateUserAsync(int userId, UpdateUserRequest request)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null)
            return null;

        // Check if username changed and is already taken
        if (!string.IsNullOrWhiteSpace(request.Username))
        {
            var trimmedUsername = request.Username.Trim();
            if (!trimmedUsername.Equals(user.Username, StringComparison.OrdinalIgnoreCase))
            {
                var usernameExists = await _context.Users.AnyAsync(u =>
                    u.Id != userId && u.Username.ToLower() == trimmedUsername.ToLower());
                if (usernameExists)
                {
                    throw new InvalidOperationException($"Nama pengguna '{trimmedUsername}' sudah digunakan oleh akun lain.");
                }
                user.Username = trimmedUsername;
            }
        }

        // Update password if provided
        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            var trimmedPassword = request.Password.Trim();
            user.PasswordHash = HashPassword(trimmedPassword);
            user.PlainPassword = trimmedPassword;
        }

        if (request.Email != null)
            user.Email = request.Email.Trim();

        if (request.PhoneNumber != null)
            user.PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();

        if (request.Profession != null)
            user.Profession = string.IsNullOrWhiteSpace(request.Profession) ? null : request.Profession.Trim();

        if (request.Education != null)
            user.Education = string.IsNullOrWhiteSpace(request.Education) ? null : request.Education.Trim();

        if (request.Gender != null)
            user.Gender = string.IsNullOrWhiteSpace(request.Gender) ? null : request.Gender.Trim();

        if (request.Role.HasValue && Enum.IsDefined(typeof(UserRole), request.Role.Value))
            user.Role = (UserRole)request.Role.Value;

        if (request.AvailableMinutes.HasValue)
            user.AvailableMinutes = Math.Max(0, request.AvailableMinutes.Value);

        if (request.IsActive.HasValue && request.IsActive.Value != user.IsActive)
        {
            if (!request.IsActive.Value)
            {
                var hasActiveSession = await _context.Sessions.AnyAsync(session =>
                    session.UserId == userId && session.Status == SessionStatus.Active);
                if (hasActiveSession)
                    throw new InvalidOperationException("Akun masih memiliki sesi berjalan. Akhiri sesi sebelum menonaktifkan login.");
            }
            user.IsActive = request.IsActive.Value;
        }

        user.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        _logger.LogInformation("Updated user {UserId} ({Username})", user.Id, user.Username);
        return MapToUserDto(user);
    }

    private static string HashPassword(string password)
    {
        return BCrypt.Net.BCrypt.HashPassword(password, 11);
    }

    private static bool VerifyPassword(string password, string hash)
    {
        if (string.IsNullOrEmpty(hash) || string.IsNullOrEmpty(password))
            return false;

        if (hash.StartsWith("$2a$") || hash.StartsWith("$2b$") || hash.StartsWith("$2y$") || hash.StartsWith("$2x$"))
        {
            try
            {
                return BCrypt.Net.BCrypt.Verify(password, hash);
            }
            catch
            {
                return false;
            }
        }

        // Legacy PBKDF2 fallback
        try
        {
            const string salt = "cafe_management_salt_2024";
            string hashed = Convert.ToBase64String(KeyDerivation.Pbkdf2(
                password: password,
                salt: System.Text.Encoding.UTF8.GetBytes(salt),
                prf: KeyDerivationPrf.HMACSHA256,
                iterationCount: 10000,
                numBytesRequested: 256 / 8));

            return hashed == hash;
        }
        catch
        {
            return false;
        }
    }

    private static bool VerifyStaffPassword(User user, string password, string hash)
    {
        if (VerifyPassword(password, hash))
            return true;

        try
        {
            var identityHasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
            return identityHasher.VerifyHashedPassword(user, hash, password) !=
                Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static UserDto MapToUserDto(User user)
    {
        return new UserDto
        {
            Id = user.Id,
            Username = user.Username,
            PlainPassword = user.PlainPassword,
            Email = user.Email,
            PhoneNumber = user.PhoneNumber,
            Profession = user.Profession,
            Education = user.Education,
            Gender = user.Gender,
            Role = (int)user.Role,
            AvailableMinutes = user.AvailableMinutes,
            IsActive = user.IsActive,
            LastLoginTime = user.LastLoginTime,
            CreatedAt = user.CreatedAt,
            UpdatedAt = user.UpdatedAt
        };
    }

    private static SessionDto MapToSessionDto(Session session)
    {
        return new SessionDto
        {
            Id = session.Id,
            ClientId = session.ClientId,
            UserId = session.UserId ?? 0,
            StartTime = session.StartTime,
            EndTime = session.EndTime,
            Status = (int)session.Status,
            DurationMinutes = session.DurationMinutes,
            ServerTimeUtc = DateTime.UtcNow
        };
    }
}