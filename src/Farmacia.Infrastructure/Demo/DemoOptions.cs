namespace Farmacia.Infrastructure.Demo;

/// <summary>The public demo (ADR 0022). Off by default: only the published demo turns it on.</summary>
public sealed class DemoOptions
{
    public const string SectionName = "Demo";

    public bool Enabled { get; set; }

    public string PharmacyName { get; set; } = "Droguería La Esperanza";

    /// <summary>Without the verification digit; it is calculated.</summary>
    public string PharmacyNitNumber { get; set; } = "901555123";
}
