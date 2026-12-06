namespace RealEstate.domain
{
    public static class PersonNameFormatter
    {
        public static string? NormalizeOptionalName(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        public static string FormatFullName(string? firstName, string? middleName, string? lastName)
        {
            string? first = NormalizeOptionalName(firstName);
            string? middle = NormalizeOptionalName(middleName);
            string? last = NormalizeOptionalName(lastName);

            return string.Join(
                ' ',
                new[] { first, middle, last }.Where(part => part is not null));
        }
    }
}
