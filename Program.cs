using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

Console.OutputEncoding = Encoding.UTF8;
if (args is ["--help"] or ["-h"] || args.Length != 4)
{
    Console.WriteLine("dotnet run -- source.json migrations.json <версия> <новый-файл|--dry-run>");
    return args.Length == 1 && args[0] is "--help" or "-h" ? 0 : 2;
}

try
{
    if (!int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var target) || target < 1)
        throw new InvalidDataException("Целевая версия должна быть положительным целым числом.");

    using var source = File.OpenRead(args[0]);
    var configuration = JsonNode.Parse(source) as JsonObject
        ?? throw new InvalidDataException("Конфигурация должна быть JSON-объектом.");
    using var rules = File.OpenRead(args[1]);
    var steps = JsonSerializer.Deserialize<Migration[]>(rules, JsonSerializerOptions.Web)
        ?? throw new InvalidDataException("Правила должны быть JSON-массивом.");
    Migrator.Apply(configuration, steps, target);

    var result = configuration.ToJsonString(new JsonSerializerOptions(JsonSerializerOptions.Web)
    {
        WriteIndented = true
    });
    if (args[3] == "--dry-run")
        Console.WriteLine(result);
    else
        WriteNew(args[3], result);
    return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
                              ArgumentException or InvalidDataException or InvalidOperationException)
{
    Console.Error.WriteLine($"Ошибка миграции — {error.Message}");
    return 1;
}

static void WriteNew(string path, string content)
{
    var destination = Path.GetFullPath(path);
    var temporary = destination + $".{Guid.NewGuid():N}.tmp";
    var created = false;
    try
    {
        using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
        {
            created = true;
            using var writer = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            writer.WriteLine(content);
        }
        File.Move(temporary, destination);
    }
    finally
    {
        if (created)
            File.Delete(temporary);
    }
}

sealed record Migration(int From, Operation[] Operations);
sealed record Operation(string Op, string? Path, string? To, JsonElement Value);

static class Migrator
{
    public static void Apply(JsonObject configuration, Migration[] steps, int target)
    {
        if (configuration["version"] is not JsonValue tag || !tag.TryGetValue<int>(out var version) || version < 1)
            throw new InvalidDataException("Поле version должно быть положительным целым числом.");
        if (target < version)
            throw new InvalidDataException("Обратная миграция не предусмотрена.");

        var byVersion = new Dictionary<int, Migration>();
        foreach (var step in steps)
        {
            if (step is null || step.From < 1 || step.Operations is null || !byVersion.TryAdd(step.From, step))
                throw new InvalidDataException("Для каждой исходной версии допустим один шаг со списком операций.");
        }

        for (; version < target; version++)
        {
            if (!byVersion.TryGetValue(version, out var step))
                throw new InvalidDataException($"Отсутствует правило для версии {version}.");
            foreach (var operation in step.Operations)
                Execute(configuration, operation);
            configuration["version"] = version + 1;
        }
    }

    private static void Execute(JsonObject root, Operation operation)
    {
        if (operation is null)
            throw new InvalidDataException("Пустая операция.");
        var path = ParsePath(operation.Path);

        switch (operation.Op)
        {
            case "default":
                if (operation.Value.ValueKind == JsonValueKind.Undefined)
                    throw new InvalidDataException("Операция default требует поле value.");
                var defaultParent = Parent(root, path, create: true);
                if (!defaultParent.ContainsKey(path[^1]))
                    defaultParent.Add(path[^1], JsonNode.Parse(operation.Value.GetRawText()));
                break;

            case "rename":
                var destination = ParsePath(operation.To);
                if (destination.Length >= path.Length && destination.Take(path.Length).SequenceEqual(path))
                    throw new InvalidDataException("Нельзя переместить поле внутрь самого себя.");
                var oldParent = Parent(root, path, create: false);
                if (!oldParent.TryGetPropertyValue(path[^1], out var oldValue))
                    throw new InvalidDataException($"Поле {operation.Path} отсутствует.");
                var newParent = Parent(root, destination, create: true);
                if (newParent.ContainsKey(destination[^1]))
                    throw new InvalidDataException($"Поле назначения {operation.To} уже существует.");
                oldParent.Remove(path[^1]);
                newParent.Add(destination[^1], oldValue);
                break;

            case "remove":
                if (!Parent(root, path, create: false).Remove(path[^1]))
                    throw new InvalidDataException($"Поле {operation.Path} отсутствует.");
                break;

            default:
                throw new InvalidDataException($"Неизвестная операция {operation.Op}.");
        }
    }

    private static string[] ParsePath(string? text)
    {
        var parts = text?.Split('.');
        if (parts is null || parts.Length > 32 || parts[0] == "version" ||
            parts.Any(part => part.Length == 0 ||
                part.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-'))))
            throw new InvalidDataException($"Недопустимый путь {text ?? "(пустой)"}.");
        return parts;
    }

    private static JsonObject Parent(JsonObject root, string[] path, bool create)
    {
        var current = root;
        foreach (var part in path.AsSpan(0, path.Length - 1))
        {
            if (!current.TryGetPropertyValue(part, out var child) && create)
            {
                child = new JsonObject();
                current.Add(part, child);
            }
            current = child as JsonObject
                ?? throw new InvalidDataException($"Компонент пути {part} должен быть объектом.");
        }
        return current;
    }
}
