using Npgsql;

namespace NexoLaboral.Platform.Api.Infrastructure;

internal static class NpgsqlReaderExtensions
{
    public static DateTimeOffset GetUtcTimestamp(this NpgsqlDataReader reader, int ordinal)
    {
        DateTime value = reader.GetDateTime(ordinal);
        return new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }

    public static DateTimeOffset? GetUtcTimestampOrNull(this NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetUtcTimestamp(ordinal);
}
