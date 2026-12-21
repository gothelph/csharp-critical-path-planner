using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;
if (args is ["--help"] or ["-h"] || args.Length != 1)
{
    Console.WriteLine("dotnet run -- project.json");
    return args.Length == 1 ? 0 : 2;
}

try
{
    using var input = File.OpenRead(args[0]);
    var jobs = JsonSerializer.Deserialize<Job[]>(input, JsonSerializerOptions.Web)
        ?? throw new InvalidDataException("Ожидается JSON-массив задач.");
    var plan = Planner.Calculate(jobs);
    Console.WriteLine($"Длительность проекта {plan.Duration}.");
    Console.WriteLine($"Критический путь {string.Join(" → ", plan.Path)}.");
    Console.WriteLine("Задача\tРаннее начало\tРаннее окончание\tПозднее начало\tРезерв");
    foreach (var item in plan.Items)
    {
        Console.WriteLine($"{item.Id}\t{item.Earliest}\t{item.Finish}\t" +
                          $"{item.Latest}\t{item.Latest - item.Earliest}");
    }
    return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                              JsonException or InvalidDataException or ArgumentException)
{
    Console.Error.WriteLine($"Ошибка плана — {error.Message}");
    return 2;
}

sealed record Job(string Id, int Duration, string[]? DependsOn);
sealed record Slot(string Id, long Earliest, long Finish, long Latest);
sealed record Plan(long Duration, string[] Path, Slot[] Items);

static class Planner
{
    private static readonly StringComparer Names = StringComparer.Ordinal;

    public static Plan Calculate(Job[] jobs)
    {
        if (jobs.Length == 0)
            throw new InvalidDataException("Добавьте хотя бы одну задачу.");

        var nodes = new Dictionary<string, Job>(Names);
        foreach (var job in jobs)
        {
            if (job is null || string.IsNullOrWhiteSpace(job.Id) || job.Id.Any(char.IsControl) ||
                job.Id != job.Id.Trim() || job.Duration < 1)
                throw new InvalidDataException("Задаче нужны ID и положительная целая длительность.");
            if (!nodes.TryAdd(job.Id, job))
                throw new InvalidDataException($"ID {job.Id} повторяется.");
        }

        var followers = nodes.Keys.ToDictionary(id => id, _ => new List<string>(), Names);
        var pending = nodes.Keys.ToDictionary(id => id, _ => 0, Names);
        foreach (var job in jobs)
        {
            foreach (var dependency in (job.DependsOn ?? []).Distinct(Names))
            {
                if (dependency is null || !nodes.ContainsKey(dependency))
                    throw new InvalidDataException($"У задачи {job.Id} указана неизвестная зависимость.");
                followers[dependency].Add(job.Id);
                pending[job.Id]++;
            }
        }

        var ready = new PriorityQueue<string, string>(Names);
        foreach (var (id, count) in pending)
        {
            if (count == 0)
                ready.Enqueue(id, id);
        }

        var order = new List<string>();
        var earliest = nodes.Keys.ToDictionary(id => id, _ => 0L, Names);
        var predecessor = new Dictionary<string, string>(Names);
        while (ready.TryDequeue(out var id, out _))
        {
            order.Add(id);
            var finish = earliest[id] + nodes[id].Duration;
            foreach (var next in followers[id])
            {
                if (finish > earliest[next])
                {
                    earliest[next] = finish;
                    predecessor[next] = id;
                }
                if (--pending[next] == 0)
                    ready.Enqueue(next, next);
            }
        }
        if (order.Count != jobs.Length)
            throw new InvalidDataException("Зависимости содержат цикл.");

        var duration = order.Max(id => earliest[id] + nodes[id].Duration);
        var latest = new Dictionary<string, long>(Names);
        for (var index = order.Count - 1; index >= 0; index--)
        {
            var id = order[index];
            var finish = followers[id].Count == 0 ? duration : followers[id].Min(next => latest[next]);
            latest[id] = finish - nodes[id].Duration;
        }

        var last = order.Where(id => earliest[id] + nodes[id].Duration == duration).Min(Names)!;
        var path = new List<string> { last };
        while (predecessor.TryGetValue(path[^1], out var previous))
            path.Add(previous);
        path.Reverse();
        var slots = order.Select(id =>
            new Slot(id, earliest[id], earliest[id] + nodes[id].Duration, latest[id])).ToArray();
        return new Plan(duration, path.ToArray(), slots);
    }
}
