namespace Installo.Core.Build;

/// <summary>Diagnostic codes of merge module support: INS1170-INS1173 (YAML), INS3200-INS3209 (builder), INS4200-INS4202 (lint).</summary>
public static class MergeModuleCodes
{
    /// <summary>A merge module file does not have the .msm extension.</summary>
    public const string NotMsm = "INS1170";

    /// <summary><c>mergeModules[].language</c> is not a language id between 0 and 65535.</summary>
    public const string InvalidLanguage = "INS1171";

    /// <summary><c>mergeModules[].directory</c> is not <c>INSTALLDIR</c> or a relative folder path.</summary>
    public const string InvalidDirectory = "INS1172";

    /// <summary>The same merge module file is listed twice.</summary>
    public const string DuplicateModule = "INS1173";

    /// <summary>A merge module is missing, cannot be opened, or has no ModuleSignature row.</summary>
    public const string ModuleUnreadable = "INS3200";

    /// <summary>The platform (error for a 64-bit module in a 32-bit package, warning the other way round) or language of a module does not match.</summary>
    public const string ModuleMismatch = "INS3201";

    /// <summary>The module is configurable (ModuleSubstitution or ModuleConfiguration has rows), which is not supported.</summary>
    public const string ConfigurableModule = "INS3202";

    /// <summary>A module needs another module (ModuleDependency) that is not merged or is too old.</summary>
    public const string MissingDependency = "INS3203";

    /// <summary>A module excludes (ModuleExclusion) another module that is merged.</summary>
    public const string ExcludedModule = "INS3204";

    /// <summary>A module row has the same key as an existing row with different data, or the same module is merged twice.</summary>
    public const string ConflictingRow = "INS3205";

    /// <summary>A table of the module is not supported, has an unexpected layout, or holds an invalid row.</summary>
    public const string UnsupportedTable = "INS3206";

    /// <summary>The module cabinet is missing, cannot be extracted, or lacks a file that the File table lists.</summary>
    public const string ModuleCabinet = "INS3207";

    /// <summary>A module sequence action cannot be placed (unknown BaseAction, no free number, or a fixed number already in use).</summary>
    public const string SequenceUnresolved = "INS3208";

    /// <summary>Warning: a property of the module was not merged because the package already defines it.</summary>
    public const string PropertyKept = "INS3209";

    /// <summary>Warning: the module writes to HKEY_LOCAL_MACHINE but the package is per-user.</summary>
    public const string ModuleMachineWideInUserPackage = "INS4200";

    /// <summary>Info: the module contains custom actions, which run code during install.</summary>
    public const string ModuleCustomActions = "INS4201";

    /// <summary>Info: the module language differs from the product language.</summary>
    public const string ModuleLanguageDiffers = "INS4202";
}
