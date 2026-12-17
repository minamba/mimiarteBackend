namespace Mimiarte.IdentityServer.Pages.Account
{
    /// <summary>Pays proposés à l'inscription : la liste commune (Shared/Countries.cs).</summary>
    public static class Countries
    {
        public static IEnumerable<(string Code, string Name)> All => Mimiarte.Security.ResidenceCountries.All.Select(c => (c.Code, c.Name));
        public static bool IsKnown(string? code) => Mimiarte.Security.ResidenceCountries.IsKnown(code);
        public static string Name(string? code) => Mimiarte.Security.ResidenceCountries.Name(code);
    }
}
