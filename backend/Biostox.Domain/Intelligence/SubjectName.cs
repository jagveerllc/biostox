namespace Biostox.Domain.Intelligence;

/// <summary>
/// A known name of a drug or condition and the subject it means, found by <see cref="Key"/> (the name without case,
/// spaces and punctuation). Drugs and products share the kind <see cref="SubjectKind.Intervention"/>.
/// </summary>
public sealed class SubjectName
{
    public const int MaxKeyLength = 200;

    private SubjectName()
    {
    }

    public SubjectName(SubjectKind kind, string key, string subjectId, string label, string basis)
    {
        Kind = kind;
        Key = key;
        SubjectId = subjectId;
        Label = label;
        Basis = basis;
    }

    public SubjectKind Kind { get; private set; }
    public string Key { get; private set; } = "";
    public string SubjectId { get; private set; } = "";

    /// <summary>The name as people write it.</summary>
    public string Label { get; private set; } = "";

    /// <summary>Who says so: <see cref="SubjectNameBasis"/>.</summary>
    public string Basis { get; private set; } = "";
}

public static class SubjectNameBasis
{
    /// <summary>A curator approved it.</summary>
    public const string Reviewed = "reviewed";

    /// <summary>The bundled list has it.</summary>
    public const string List = "list";

    /// <summary>An FDA approval has the brand with its one ingredient.</summary>
    public const string Approval = "approval";

    /// <summary>Studies register it as another name of their treatment.</summary>
    public const string Study = "study";
}
