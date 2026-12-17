namespace Mimiarte.IdentityServer.Security
{
    public static class OidcConstants
    {
        /// <summary>Scope demandé par le front pour appeler l'Api.</summary>
        public const string ApiScope = "mimiarte_api";

        /// <summary>Audience (resource) des jetons d'accès : doit correspondre à la validation côté Api.</summary>
        public const string ApiResource = "mimiarte-api";
    }
}
