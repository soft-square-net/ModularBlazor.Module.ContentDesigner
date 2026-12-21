using System.Text.Json;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;

/// <summary>
/// A DynamicFields display as it was when the design was published (<see cref="PostDesign.PublishedDisplays"/>): the
/// field and key it was asked by, the field <paramref name="Versions"/> it serves on the page, and DynamicFields'
/// resolved display itself (its revision and trees).
/// </summary>
public sealed record PublishedDisplay(string Field, string Key, IReadOnlyList<int> Versions, JsonElement Display);
