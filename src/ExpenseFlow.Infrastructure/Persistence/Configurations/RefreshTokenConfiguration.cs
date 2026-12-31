using ExpenseFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseFlow.Infrastructure.Persistence.Configurations;

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens");

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.TokenHash).HasColumnType("char(64)").IsRequired();
        builder.Property(t => t.RevokedReason).HasConversion<string>().HasMaxLength(32);

        // Revoking becomes "UPDATE ... WHERE RevokedAtUtc IS NULL", so of two parallel requests
        // using the same token only one can succeed.
        builder.Property(t => t.RevokedAtUtc).IsConcurrencyToken();

        builder.HasIndex(t => t.TokenHash).IsUnique().HasDatabaseName("UX_RefreshTokens_TokenHash");
        builder.HasIndex(t => t.TokenFamilyId).HasDatabaseName("IX_RefreshTokens_TokenFamilyId");
        builder.HasIndex(t => t.UserId).HasDatabaseName("IX_RefreshTokens_UserId");

        // Both serve the cleanup of old tokens.
        builder.HasIndex(t => t.ExpiresAtUtc).HasDatabaseName("IX_RefreshTokens_ExpiresAtUtc");
        builder.HasIndex(t => t.RevokedAtUtc)
            .HasFilter("[RevokedAtUtc] IS NOT NULL")
            .HasDatabaseName("IX_RefreshTokens_RevokedAtUtc");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<RefreshToken>()
            .WithMany()
            .HasForeignKey(t => t.ReplacedByTokenId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
