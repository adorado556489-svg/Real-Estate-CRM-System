using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using RealEstate.domain.entities;
using RealEstate.infrastructure.identity;
using System;
using System.Collections.Generic;
using System.Text;

namespace RealEstate.infrastructure.data
{
    public class MasterCRMdbContext : IdentityDbContext<ApplicationUser>
    {
        public DbSet<Company> Companies => Set<Company>();

        public DbSet<CompanyDatabase> CompanyDatabases => Set<CompanyDatabase>();

        public DbSet<Device> Devices => Set<Device>();

        public DbSet<PlatformAuditLog> PlatformAuditLogs => Set<PlatformAuditLog>();

        public MasterCRMdbContext(DbContextOptions<MasterCRMdbContext> options) : base(options) { }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<Company>(static entity =>
            {
                entity.HasKey(e => e.CompanyId);

                entity.Property(x => x.CompanyCode)
                .HasMaxLength(50)
                .IsRequired();

                entity.Property(e => e.CompanyName)
                .HasMaxLength(200)
                .IsRequired();

                entity.HasIndex(e => e.CompanyCode)
                    .IsUnique();
            });


            builder.Entity<Device>(entity =>
            {
                entity.HasKey(x => x.DeviceId);

                entity.Property(x => x.DeviceCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.DeviceName)
                    .HasMaxLength(200)
                    .IsRequired();

                entity.HasOne(x => x.Company)
                    .WithMany(x => x.Devices)
                    .HasForeignKey(x => x.CompanyId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => new { x.CompanyId, x.DeviceCode })
                    .IsUnique();
            });


            builder.Entity<CompanyDatabase>(entity =>
            {
                entity.HasKey(x => x.Id);

                entity.Property(x => x.CompanyCode)
                .HasMaxLength(200)
                .IsRequired();

                entity.Property(x => x.CompanyName)
                .HasMaxLength(200)
                .IsRequired();

                // Nullable in this initial migration until existing hosted records are populated,
                // after which IsRequired() (NOT NULL) will be enforced.
                entity.Property(x => x.ServerName)
                .HasMaxLength(200)
                .IsRequired(false);

                entity.Property(x => x.DatabaseName)
                .HasMaxLength(200)
                .IsRequired(false);

                entity.Property(x => x.CredentialKey)
                .HasMaxLength(200)
                .IsRequired();

                entity.HasIndex(x => x.CredentialKey)
                .IsUnique();

                entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);



            });


            builder.Entity<ApplicationUser>(entity =>
            {
                entity.Property(x => x.FirstName)
                    .HasMaxLength(100)
                    .IsRequired();

                entity.Property(x => x.MiddleName)
                    .HasMaxLength(100);

                entity.Property(x => x.LastName)
                    .HasMaxLength(100)
                    .IsRequired();

                entity.Property(x => x.IsActive)
                    .HasDefaultValue(true)
                    .ValueGeneratedNever();

                entity.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("SYSUTCDATETIME()");

                entity.HasOne(x => x.Company)
                    .WithMany()
                    .HasForeignKey(x => x.CompanyId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .IsRequired(false);

                entity.HasIndex(x => x.CompanyId);
            });

            builder.Entity<PlatformAuditLog>(entity =>
            {
                entity.HasKey(x => x.PlatformAuditLogId);

                entity.Property(x => x.ActorUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.ActorDisplayName)
                    .HasMaxLength(200)
                    .IsRequired();

                entity.Property(x => x.ActorEmail)
                    .HasMaxLength(256);

                entity.Property(x => x.ActorRole)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.Action)
                    .HasMaxLength(60)
                    .IsRequired();

                entity.Property(x => x.EntityType)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.EntityId)
                    .HasMaxLength(100)
                    .IsRequired();

                entity.Property(x => x.TargetCompanyId);

                entity.Property(x => x.EntityDisplayLabel)
                    .HasMaxLength(200);

                entity.Property(x => x.Description)
                    .HasMaxLength(500)
                    .IsRequired();

                entity.Property(x => x.OldValues);

                entity.Property(x => x.NewValues);

                entity.Property(x => x.CreatedAtUtc)
                    .HasDefaultValueSql("SYSUTCDATETIME()")
                    .IsRequired();

                entity.HasIndex(x => x.CreatedAtUtc);
                entity.HasIndex(x => new { x.TargetCompanyId, x.CreatedAtUtc });
            });

        }
    }
}
