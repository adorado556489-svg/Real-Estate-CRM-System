using Microsoft.EntityFrameworkCore;
using RealEstate.domain.entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace RealEstate.infrastructure.data
{
    public class TenantCRMdbContext : DbContext
    {
        public DbSet<Property> Properties => Set<Property>();

        public TenantCRMdbContext(
            DbContextOptions<TenantCRMdbContext> options)
            : base(options)
        {
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<Property>(entity =>
            {
                entity.HasKey(x => x.PropertyId);

                entity.Property(x => x.PropertyCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.PropertyName)
                    .HasMaxLength(200)
                    .IsRequired();

                entity.Property(x => x.PropertyType)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.Address)
                    .HasMaxLength(300)
                    .IsRequired();

                entity.Property(x => x.Price)
                    .HasPrecision(18, 2);

                entity.HasIndex(x => x.PropertyCode)
                    .IsUnique();
            });
        }
    }
}
