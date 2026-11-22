using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace TeleMonocle.Core;

internal sealed class JsonSettingsFile<T>(string path, JsonTypeInfo<T> typeInfo) where T : class
{
    private readonly string _path = Path.GetFullPath(path);

    public T? Load()
    {
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 65_536) return null;
            return JsonSerializer.Deserialize(stream, typeInfo);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public bool Update(Func<T?, T> update)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var deadline = Environment.TickCount64 + 2000;
            while (true)
            {
                FileStream transaction;
                try { transaction = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) when (Environment.TickCount64 < deadline) { Thread.Sleep(Random.Shared.Next(3, 13)); continue; }
                using (transaction) return Save(update(Load()));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return false; }
    }

    public bool Save(T value)
    {
        string? temporary = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(stream, value, typeInfo);
            for (var attempt = 0; ; attempt++)
            {
                try { File.Move(temporary, _path, overwrite: true); break; }
                catch (Exception exception) when (attempt < 7 &&
                    exception is IOException or UnauthorizedAccessException &&
                    (exception.HResult & 0xffff) is 5 or 32 or 33)
                {
                    Thread.Sleep(5 << attempt);
                }
            }
            temporary = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            if (temporary is not null)
            {
                try { File.Delete(temporary); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
