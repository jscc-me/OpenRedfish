namespace OpenRedfish.Core.Models;

/// <summary>
/// Protocol features advertised by <c>ProtocolFeaturesSupported</c>.
/// <c>null</c> means the target did not advertise the flag, <c>false</c> means it
/// explicitly does not support it, <c>true</c> means it does.
/// </summary>
public sealed record RedfishServiceCapabilities
{
    /// <summary>False when <c>ProtocolFeaturesSupported</c> is absent entirely.</summary>
    public bool IsAdvertised { get; init; }

    public bool? Alias { get; init; }
    public bool? ClientContextQuery { get; init; }
    public bool? ExcerptQuery { get; init; }
    public bool? FilterQuery { get; init; }
    public bool? FilterQueryComparisonOperations { get; init; }
    public bool? FilterQueryCompoundOperations { get; init; }
    public bool? IncludeOriginOfConditionQuery { get; init; }
    public bool? MultipleHttpRequests { get; init; }
    public bool? OnlyMemberQuery { get; init; }
    public bool? SelectQuery { get; init; }
    public bool? TopSkipQuery { get; init; }

    public bool? ExpandAll { get; init; }
    public bool? ExpandLevels { get; init; }
    public bool? ExpandLinks { get; init; }
    public int? ExpandMaxLevels { get; init; }
    public bool? ExpandNoLinks { get; init; }

    public bool? DeepPatch { get; init; }
    public bool? DeepPost { get; init; }
    public int? DeepMaxLevels { get; init; }
}
