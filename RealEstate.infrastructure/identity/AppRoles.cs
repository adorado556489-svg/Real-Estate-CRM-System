using System.Collections.Generic;

namespace RealEstate.infrastructure.identity
{
    public static class AppRoles
    {
        public const string SuperAdmin = "SuperAdmin";
        public const string Admin = "Admin";
        public const string Agent = "Agent";

        public static readonly IReadOnlyList<string> CompanyRoles = new[]
        {
            Admin,
            Agent
        };

        public static readonly IReadOnlyList<string> All = new[]
        {
            SuperAdmin,
            Admin,
            Agent
        };
    }
}
