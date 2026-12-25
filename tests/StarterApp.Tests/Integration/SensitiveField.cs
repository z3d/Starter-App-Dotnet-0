namespace StarterApp.Tests.Integration;

// InClear: the tables that keep it readable, as schema.table. Encrypted, or shortened, it is in none.
public sealed record SensitiveField(string Property, params string[] InClear);
