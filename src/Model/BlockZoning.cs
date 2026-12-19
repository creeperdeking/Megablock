namespace Megablock;

public enum ResidentialDensityTier : byte
{
    None = 0, Detached15 = 1, Duplex26 = 2, Townhouse42 = 3, LowRise90 = 4, MidRise180 = 5, HighRise360 = 6
}

public static class ResidentialDensityExtensions
{
    public static int MaxDuPerHa(this ResidentialDensityTier tier) => tier switch
    {
        ResidentialDensityTier.None => 0,
        ResidentialDensityTier.Detached15 => 15,
        ResidentialDensityTier.Duplex26 => 26,
        ResidentialDensityTier.Townhouse42 => 42,
        ResidentialDensityTier.LowRise90 => 90,
        ResidentialDensityTier.MidRise180 => 180,
        ResidentialDensityTier.HighRise360 => 360,
        _ => throw new ArgumentOutOfRangeException(nameof(tier))
    };
}

[Flags]
public enum BlockUses : byte { None = 0, Residential = 1, Commercial = 2, Office = 4, Industrial = 8, Park = 16 }

public readonly record struct BlockZoning(ResidentialDensityTier MaxResidential, BlockUses AllowedUses);
