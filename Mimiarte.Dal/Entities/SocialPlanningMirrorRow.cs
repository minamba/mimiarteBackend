namespace Mimiarte.Dal.Entities
{
    /// <summary>Table NEUVE social_planning_mirror (migration additive AddSocialPlanningMirror) : une ligne par source.</summary>
    public class SocialPlanningMirrorRow
    {
        public string Key { get; set; } = "instagram";
        public string SourceSha256 { get; set; } = "";
        public string ItemsJson { get; set; } = "[]";
        public int ItemCount { get; set; }
        public DateTime? GeneratedAtUtc { get; set; }
        public DateTime ReceivedAtUtc { get; set; }
    }
}
