namespace MyConsole.Terminal;

/// <summary>A picture a program drew inline: encoded file data anchored to an absolute line, spanning Cols x Rows cells.</summary>
public sealed record InlineImage(long Line, byte[] Data, int Cols, int Rows);
