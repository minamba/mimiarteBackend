namespace Mimiarte.IdentityServer.Security
{
    public static class Roles
    {
        public const string SuperAdmin = "SuperAdmin";   // propriétaire : tous les droits, gestion des admins
        public const string Admin = "Admin";             // accès au back-office
        public const string Customer = "Customer";       // client du site

        public static readonly string[] All = { SuperAdmin, Admin, Customer };
    }
}
