using System.Text.Json.Serialization;
using Installo.Core.Diagnostics;

namespace Installo.Core.Model;

/// <summary>
/// Where each model object was written in the YAML file, so that the builder can report a problem with the exact
/// file(line,col) of the entry that caused it. Objects are matched by reference; a copy made with <c>with</c> has no location.
/// </summary>
public sealed class SourceMap
{
    private readonly Dictionary<object, SourceLocation> _locations = new(ReferenceEqualityComparer.Instance);

    /// <summary>Remembers the location of a model object.</summary>
    public void Add(object model, SourceLocation location) => _locations[model] = location;

    /// <summary>The location of a model object, or null when unknown.</summary>
    public SourceLocation? Find(object? model) => model is not null && _locations.TryGetValue(model, out var location) ? location : null;
}
