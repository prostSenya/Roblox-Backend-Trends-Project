namespace Roblox.Trends.Infrastructure.Persistence.Entities;

public sealed class NoteRow : RetainedRow
{
	public Guid Id { get; set; }
	public string TargetKind { get; set; } = string.Empty;
	public string TargetId { get; set; } = string.Empty;
	public string Author { get; set; } = string.Empty;
	public string Text { get; set; } = string.Empty;
	public DateTime CreatedAtUtc { get; set; }
}
