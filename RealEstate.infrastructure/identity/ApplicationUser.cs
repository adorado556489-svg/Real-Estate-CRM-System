using Microsoft.AspNetCore.Identity;
using RealEstate.domain.entities;
using System;

namespace RealEstate.infrastructure.identity
{
    public class ApplicationUser : IdentityUser
    {
        public string FirstName { get; set; } = string.Empty;

        public string? MiddleName { get; set; }

        public string LastName { get; set; } = string.Empty;

        public int CompanyId { get; set; }

        public Company Company { get; set; } = null!;

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
