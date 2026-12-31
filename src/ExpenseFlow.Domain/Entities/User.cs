using ExpenseFlow.Domain.Enums;
using ExpenseFlow.Domain.Exceptions;

namespace ExpenseFlow.Domain.Entities;

public sealed class User
{
    private User() { } // EF Core

    public User(Guid id, string fullName, string email, UserRole role, Guid departmentId)
    {
        if (string.IsNullOrWhiteSpace(fullName)) throw new DomainException("Full name is required.");
        if (string.IsNullOrWhiteSpace(email)) throw new DomainException("Email is required.");

        Id = id;
        FullName = fullName.Trim();
        Email = email.Trim().ToLowerInvariant();
        Role = role;
        DepartmentId = departmentId;
    }

    public Guid Id { get; private set; }
    public string FullName { get; private set; } = null!;
    public string Email { get; private set; } = null!;
    public UserRole Role { get; private set; }
    public Guid DepartmentId { get; private set; }
    public Department Department { get; private set; } = null!;

    /// <summary>PBKDF2 hash. Null means no password has been set, so the user cannot log in.</summary>
    public string? PasswordHash { get; private set; }

    public void SetPasswordHash(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash)) throw new DomainException("Password hash is required.");
        PasswordHash = passwordHash;
    }
}
