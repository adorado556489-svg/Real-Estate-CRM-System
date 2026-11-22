using System.Collections.Generic;

namespace RealEstate.infrastructure.identity
{
    public static class AppRoles
    {
        public const string Admin = "Admin";
        public const string Agent = "Agent";

        public static readonly IReadOnlyList<string> All = new[]
        {
            Admin,
            Agent
        };
    }
}
