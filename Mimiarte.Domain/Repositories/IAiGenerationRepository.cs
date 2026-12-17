using Mimiarte.Domain.Models;

namespace Mimiarte.Domain.Repositories
{
    public interface IAiGenerationRepository
    {
        Task<AiGenerationJob> AddAsync(AiGenerationJob job);
        Task<AiGenerationJob?> GetAsync(int id);
        Task<IReadOnlyList<AiGenerationJob>> ListAsync(int count);
        Task SaveAsync(AiGenerationJob job);

        /// <summary>Au démarrage : générations restées « en cours » (serveur arrêté) → échec ; renvoie celles « en attente ».</summary>
        Task<IReadOnlyList<int>> RecoverAsync();
    }
}
