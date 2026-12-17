using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using AiJobStatus = Mimiarte.Domain.Models.AiJobStatus;
using ItemModel = Mimiarte.Domain.Models.AiGenerationItem;
using JobModel = Mimiarte.Domain.Models.AiGenerationJob;

namespace Mimiarte.Dal.Repositories
{
    public class AiGenerationRepository : IAiGenerationRepository
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private readonly MimiarteDatabaseContext _context;

        public AiGenerationRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<JobModel> AddAsync(JobModel job)
        {
            var entity = new AiGenerationJob();
            Copy(job, entity);
            _context.AiGenerationJobs.Add(entity);
            await _context.SaveChangesAsync();
            job.Id = entity.Id;
            return job;
        }

        public async Task<JobModel?> GetAsync(int id)
        {
            var entity = await _context.AiGenerationJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id);
            return entity == null ? null : ToModel(entity);
        }

        public async Task<IReadOnlyList<JobModel>> ListAsync(int count)
        {
            var rows = await _context.AiGenerationJobs.AsNoTracking().OrderByDescending(j => j.CreatedAt).Take(count).ToListAsync();
            return rows.Select(ToModel).ToList();
        }

        public async Task SaveAsync(JobModel job)
        {
            var entity = await _context.AiGenerationJobs.FirstOrDefaultAsync(j => j.Id == job.Id)
                ?? throw new InvalidOperationException($"Génération {job.Id} introuvable.");
            Copy(job, entity);
            await _context.SaveChangesAsync();
        }

        public async Task<IReadOnlyList<int>> RecoverAsync()
        {
            var running = await _context.AiGenerationJobs.Where(j => j.Status == AiJobStatus.Running).ToListAsync();
            foreach (var job in running)
            {
                job.Status = AiJobStatus.Failed;
                job.Error = "Interrompue par un redémarrage du serveur.";
                job.FinishedAt = DateTime.UtcNow;
            }
            await _context.SaveChangesAsync();
            return await _context.AiGenerationJobs.Where(j => j.Status == AiJobStatus.Pending).OrderBy(j => j.Id).Select(j => j.Id).ToListAsync();
        }

        private static void Copy(JobModel m, AiGenerationJob e)
        {
            e.CollectionId = m.CollectionId;
            e.ThemeId = m.ThemeId;
            e.TargetArtworkId = m.TargetArtworkId;
            e.Count = m.Count;
            e.AspectRatio = m.AspectRatio;
            e.ImageModel = m.ImageModel;
            e.Upscale = m.Upscale;
            e.Instructions = m.Instructions;
            e.Status = m.Status;
            e.Step = m.Step;
            e.CreatedBy = m.CreatedBy;
            e.CreatedAt = m.CreatedAt;
            e.StartedAt = m.StartedAt;
            e.FinishedAt = m.FinishedAt;
            e.Credits = m.Credits;
            e.ClaudeCostUsd = m.ClaudeCostUsd;
            e.Error = m.Error?.Length > 1000 ? m.Error[..1000] : m.Error;
            e.ItemsJson = JsonSerializer.Serialize(m.Items, Json);
        }

        private static JobModel ToModel(AiGenerationJob e) => new()
        {
            Id = e.Id,
            CollectionId = e.CollectionId,
            ThemeId = e.ThemeId,
            TargetArtworkId = e.TargetArtworkId,
            Count = e.Count,
            AspectRatio = e.AspectRatio,
            ImageModel = e.ImageModel,
            Upscale = e.Upscale,
            Instructions = e.Instructions,
            Status = e.Status,
            Step = e.Step,
            CreatedBy = e.CreatedBy,
            CreatedAt = e.CreatedAt,
            StartedAt = e.StartedAt,
            FinishedAt = e.FinishedAt,
            Credits = e.Credits,
            ClaudeCostUsd = e.ClaudeCostUsd,
            Error = e.Error,
            Items = JsonSerializer.Deserialize<List<ItemModel>>(e.ItemsJson, Json) ?? new(),
        };
    }
}
