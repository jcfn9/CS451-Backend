
using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs;

// Authenticated user profile response.
public class UserProfileResponse
{
    public long UserId { get; set; }

    public string FirstName { get; set; } = "";

    public string LastName { get; set; } = "";

    public string Username { get; set; } = "";

    public string Email { get; set; } = "";

    public string DateCreated { get; set; } = "";
}

// Update authenticated user profile.
public class UpdateProfileRequest
{
    [Required]
    [MaxLength(100)]
    public string FirstName { get; set; } = "";

    [Required]
    [MaxLength(100)]
    public string LastName { get; set; } = "";

    [Required]
    [MaxLength(50)]
    public string Username { get; set; } = "";

    [Required]
    [EmailAddress]
    [MaxLength(254)]
    public string Email { get; set; } = "";

    [Required]
    [MaxLength(128)]
    public string CurrentPassword { get; set; } = "";
}

// Change authenticated user's password.
public class ChangePasswordRequest
{
    [Required]
    [MaxLength(128)]
    public string CurrentPassword { get; set; } = "";

    [Required]
    [MinLength(8)]
    [MaxLength(128)]
    public string NewPassword { get; set; } = "";

    [Required]
    [Compare(nameof(NewPassword))]
    public string ConfirmPassword { get; set; } = "";
}

// Permanently delete authenticated user's account.
public class DeleteAccountRequest
{
    [Required]
    [MaxLength(128)]
    public string CurrentPassword { get; set; } = "";

    [Required]
    public string Confirmation { get; set; } = "";
}
