namespace Roblox.Trends.Contracts;

public sealed record NoteDto(
	Guid Id,
	string Author,
	string Text,
	DateTime CreatedAtUtc);
