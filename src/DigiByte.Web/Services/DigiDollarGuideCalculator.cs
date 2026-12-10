namespace DigiByte.Web.Services;

/// <summary>Which calculator input changed last: the formula line it feeds is marked (spec 040 data-model "CalculatorInputs").</summary>
public enum CalculatorField { None, Amount, Tier, Price, Health }

/// <summary>
/// The inputs of the guide's "How the numbers work" calculator (spec 040 FR-013, FR-014, T032): the amount, the lock period, a
/// price around the sample one and the network health, each kept inside what the real mint accepts. <see cref="Example"/> is
/// the worked mint for them, from <see cref="DigiDollarGuideMath"/>.
/// </summary>
public sealed class GuideCalculatorState
{
    /// <summary>¼, ½, 1, 2 and 4 times the sample price.</summary>
    public static readonly long[] PriceSteps =
        new[] { 0.25m, 0.5m, 1m, 2m, 4m }.Select(m => (long)Math.Round(DigiDollarGuideMath.SamplePriceMicroUsd * m)).ToArray();

    /// <summary>Every band edge of the health factor and of the emergency rule.</summary>
    public static readonly int[] HealthSteps = [80, 85, 90, 95, 100, 110, 120, 150, 200];

    private int _price = 2;
    private int _health = Array.IndexOf(HealthSteps, DigiDollarGuideMath.DefaultHealth);

    public long AmountCents { get; private set; } = DigiDollarGuideMath.DefaultAmountCents;

    public int Tier { get; private set; } = DigiDollarGuideMath.DefaultTier;

    public long PriceMicroUsd => PriceSteps[_price];

    /// <summary>Where the price sits among <see cref="PriceSteps"/> (2 is the sample price).</summary>
    public int PriceIndex => _price;

    public int Health => HealthSteps[_health];

    public CalculatorField Changed { get; private set; }

    public MintWorkedExample Example => DigiDollarGuideMath.Mint(AmountCents, Tier, Health, PriceMicroUsd);

    public void SetAmount(long cents)
    {
        AmountCents = Math.Clamp(cents, DigiDollarGuideMath.MinCents, DigiDollarGuideMath.MaxCents);
        Changed = CalculatorField.Amount;
    }

    /// <summary>Lock periods 1–9; the one-hour trial is described, not chosen.</summary>
    public void SetTier(int tier)
    {
        if (tier is < 1 or > 9) return;
        Tier = tier;
        Changed = CalculatorField.Tier;
    }

    public void PriceUp() => SetPriceIndex(_price + 1);

    public void PriceDown() => SetPriceIndex(_price - 1);

    private void SetPriceIndex(int index)
    {
        _price = Math.Clamp(index, 0, PriceSteps.Length - 1);
        Changed = CalculatorField.Price;
    }

    /// <summary>Only the listed steps; any other value is ignored.</summary>
    public void SetHealth(int health)
    {
        var i = Array.IndexOf(HealthSteps, health);
        if (i < 0) return;
        _health = i;
        Changed = CalculatorField.Health;
    }

    public void HealthUp() => SetHealthIndex(_health + 1);

    public void HealthDown() => SetHealthIndex(_health - 1);

    private void SetHealthIndex(int index)
    {
        _health = Math.Clamp(index, 0, HealthSteps.Length - 1);
        Changed = CalculatorField.Health;
    }
}
