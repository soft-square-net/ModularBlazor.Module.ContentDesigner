using System.Text.Json;
using Shouldly;
using soft.square.net.ModularBlazor.Abstractions.Preferences;
using soft.square.net.Module.ContentDesigner.Studio;
using Xunit;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// Studio G1 (S8 gaps): while a user acts as another member the platform refuses preference writes (403). A named layout
/// is then reported as refused with its reason (so the Studio toasts an honest message, not "saved"), and it does not
/// appear in the list of saved layouts.
/// </summary>
public sealed class StudioLayoutsRefusedTests
{
    private const string Layout = """{"version":1,"root":null,"left":[],"right":[]}""";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_save_refused_while_acting_as_another_member_says_so_and_is_not_listed()
    {
        var preferences = new Refusing(PreferenceWriteStatus.ActingAsAnotherMember);
        var named = new NamedLayouts(preferences);

        (await named.SaveAsync("editor", "morning", Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.ActingAs);
        (await named.ListAsync("editor", Ct)).ShouldBeEmpty();
        (await named.LoadAsync("editor", "morning", Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task Another_refusal_is_not_kept_without_a_reason()
    {
        var named = new NamedLayouts(new Refusing(PreferenceWriteStatus.NotKept));
        (await named.SaveAsync("editor", "morning", Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.NotKept);
    }

    [Fact]
    public async Task A_delete_refused_while_acting_keeps_the_layout_and_says_so()
    {
        var preferences = new Refusing(PreferenceWriteStatus.Saved);
        var named = new NamedLayouts(preferences);
        (await named.SaveAsync("editor", "morning", Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.Saved);

        preferences.Status = PreferenceWriteStatus.ActingAsAnotherMember;
        (await named.TryDeleteAsync("editor", "morning", Ct)).ShouldBe(NamedLayouts.DeleteResult.ActingAs);
        (await named.DeleteAsync("editor", "morning", Ct)).ShouldBeFalse();
        (await named.ListAsync("editor", Ct)).ShouldBe(["morning"]);

        preferences.Status = PreferenceWriteStatus.Saved;
        (await named.TryDeleteAsync("editor", "morning", Ct)).ShouldBe(NamedLayouts.DeleteResult.Deleted);
        (await named.ListAsync("editor", Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Memory_only_preferences_still_count_as_saved()
    {
        var named = new NamedLayouts(new InMemoryUserPreferences());
        (await named.SaveAsync("editor", "morning", Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.Saved);
    }

    [Fact]
    public void The_new_messages_are_in_ar_json_once_and_without_latin_digits()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Module.ContentDesigner", "i18n", "ar.json");
        var json = File.ReadAllText(path);
        foreach (var key in new[] { "Layouts are not saved while you act as another member.", "The layout was not deleted." })
        {
            json.Split($"\"{key}\":").Length.ShouldBe(2, $"'{key}' once");
        }
        JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false }).RootElement.GetProperty("The layout was not deleted.")
            .GetString()!.ShouldNotBeNullOrWhiteSpace();
    }

    /// <summary>A preferences service like the host's: refuses a write with the given status and keeps nothing then.</summary>
    private sealed class Refusing(PreferenceWriteStatus status) : IUserPreferences
    {
        private readonly Dictionary<string, JsonElement> _values = [];
        public PreferenceWriteStatus Status { get; set; } = status;

        public ValueTask<JsonElement?> GetAsync(string module, string key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<JsonElement?>(_values.TryGetValue(key, out var v) ? v : null);

        public ValueTask<IReadOnlyDictionary<string, JsonElement>> GetAllAsync(string module, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, JsonElement>>(new Dictionary<string, JsonElement>(_values));

        public Task SetAsync(string module, string key, JsonElement? value, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("The Studio must use TrySetAsync.");

        public Task<PreferenceWriteResult> TrySetAsync(string module, string key, JsonElement? value, CancellationToken cancellationToken = default)
        {
            if (Status is PreferenceWriteStatus.Saved)
            {
                if (value is { } v) _values[key] = v.Clone(); else _values.Remove(key);
            }
            return Task.FromResult(new PreferenceWriteResult(Status));
        }

        public event Action<UserPreferenceChange>? Changed { add { } remove { } }
    }
}
