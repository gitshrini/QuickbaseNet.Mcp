using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using QuickbaseNet.Mcp.Tests.Fakes;

namespace QuickbaseNet.Mcp.Tests;

/// <summary>Builds the server's services against a fake realm for tests that call tools directly.</summary>
public sealed class Harness : IDisposable
{
    private readonly ServiceProvider _services;
    private readonly IServiceScope _scope;

    public Harness(Dictionary<string, string?>? overrides = null, string caller = "tester")
    {
        Settings = Load(overrides);
        Caller = new TestCaller(caller);

        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(Time);
        services.AddSingleton<ICaller>(Caller);
        services.AddSingleton(new AuditLog(Audit));
        services.AddQuickbaseMcp(Settings);
        services.AddTransient(_ => Realm.CreateClient());

        _services = services.BuildServiceProvider();
        _scope = _services.CreateScope();
    }

    public FakeQuickbase Realm { get; } = SampleRealm.Create();

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

    public StringWriter Audit { get; } = new();

    public TestCaller Caller { get; }

    public ServerSettings Settings { get; }

    public QuickbaseTools Read => ActivatorUtilities.CreateInstance<QuickbaseTools>(_scope.ServiceProvider);

    public ChangeTools Write => ActivatorUtilities.CreateInstance<ChangeTools>(_scope.ServiceProvider);

    public SchemaCache Schemas => _scope.ServiceProvider.GetRequiredService<SchemaCache>();

    public IReadOnlyList<string> AuditLines => [.. Audit.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)];

    public static ServerSettings Load(Dictionary<string, string?>? overrides = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["QB_REALM"] = "fake.quickbase.com",
            ["QB_USER_TOKEN"] = "test-token",
            ["QB_ALLOWED_APPS"] = SampleRealm.AppId,
            ["QB_MODE"] = "write",
            ["QB_HIDDEN_FIELDS"] = $"Salary,{SampleRealm.Projects}.13",
        };

        foreach (var (key, value) in overrides ?? [])
        {
            values[key] = value;
        }

        return ServerSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), requireToken: true);
    }

    public void Dispose()
    {
        _scope.Dispose();
        _services.Dispose();
        Audit.Dispose();
    }

    public sealed class TestCaller(string id) : ICaller
    {
        public string Id { get; set; } = id;
    }
}
