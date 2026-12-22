using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Social;

namespace Mimiarte.Api.Tests.Social
{
    /// <summary>API Meta simulée : on répond selon le chemin, et on garde chaque appel (méthode, chemin, arguments).</summary>
    public sealed class FakeGraph : IInstagramGraph
    {
        public bool IsConfigured { get; set; } = true;
        public string? IgUserId { get; set; } = "1784";
        public List<(string Method, string Path, IDictionary<string, string> Args)> Calls { get; } = new();
        public Func<string, string, IDictionary<string, string>, JsonObject> Respond { get; set; } = (_, _, _) => new JsonObject();

        public Task<JsonObject> GetAsync(string path, IDictionary<string, string> query, CancellationToken ct) => Call("GET", path, query);
        public Task<JsonObject> PostAsync(string path, IDictionary<string, string> form, CancellationToken ct) => Call("POST", path, form);

        private Task<JsonObject> Call(string m, string path, IDictionary<string, string> args)
        {
            Calls.Add((m, path, new Dictionary<string, string>(args)));
            return Task.FromResult(Respond(m, path, args));
        }

        public static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();
    }

    /// <summary>Gestionnaire HTTP simulé pour tester le vrai client (URL, formulaire, erreurs).</summary>
    public sealed class FakeHandler : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Body, string? Authorization)> Requests { get; } = new();
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Body { get; set; } = "{}";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.Method, request.RequestUri!.ToString(),
                request.Content is null ? null : await request.Content.ReadAsStringAsync(ct),
                request.Headers.Authorization?.ToString()));
            return new HttpResponseMessage(Status) { Content = new StringContent(Body) };
        }
    }

    public static class Opt
    {
        public static IOptions<InstagramOptions> Of(Action<InstagramOptions>? set = null)
        {
            var o = new InstagramOptions { IgUserId = "1784", AccessToken = "JETON-TEST", PublishMode = "reel", ContainerPollSeconds = 30 };
            set?.Invoke(o);
            return Options.Create(o);
        }
    }

    public sealed class Clock
    {
        public DateTime Now { get; set; } = new DateTime(2026, 12, 22, 17, 0, 0, DateTimeKind.Utc);
        public Func<DateTime> Fn => () => Now;
    }
}
