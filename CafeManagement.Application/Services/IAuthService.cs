using CafeManagement.Application.DTOs;

namespace CafeManagement.Application.Services;

public interface IAuthService
{
    Task<UserLoginResponse> AuthenticateUserAsync(UserLoginRequest request);
    Task<UserLoginResponseDto?> AuthenticateStaffAsync(UserLoginDto request);
    Task<UserDto?> CreateUserAsync(CreateUserRequest request);
    Task<IEnumerable<UserDto>> GetUsersAsync();
    Task<UserDto?> GetUserByIdAsync(int userId);
    Task<UserDto?> AdjustUserMinutesAsync(int userId, int adjustmentMinutes);
    Task<UserDto?> SetUserLoginPermissionAsync(int userId, bool isActive);
    Task<UserDto?> UpdateUserAsync(int userId, UpdateUserRequest request);
    Task<bool> DeleteUserAsync(int userId);
}