using Bytex.Indicators.Tests.Support;

namespace Bytex.Indicators.Tests;

// Vortex Indicator (Etienne Botes and Douglas Siepman, Technical Analysis of Stocks & Commodities, Jan 2010):
// +VM_i = |High_i - Low_{i-1}|, -VM_i = |Low_i - High_{i-1}|, TR_i = max(H_i - L_i, |H_i - C_{i-1}|, |L_i - C_{i-1}|).
// +VI = sum(+VM, n) / sum(TR, n), -VI = sum(-VM, n) / sum(TR, n).
public class VortexIndicatorTests
{
    [Fact]
    public void Two_transitions_match_hand_computed_ratios()
    {
        // (10,8,9), (12,9,11), (13,10,12):
        // T1: +VM = |12-8|=4, -VM = |9-10|=1, TR = max(3, |12-9|, |9-9|) = 3
        // T2: +VM = |13-9|=4, -VM = |10-12|=2, TR = max(3, |13-11|, |10-11|) = 3
        // Sum TR = 6, +VI = 8/6, -VI = 3/6.
        VortexIndicator vortex = new(2);

        vortex.Update(Make.Bar(high: 10m, low: 8m, close: 9m));
        Assert.False(vortex.IsInitialized);

        vortex.Update(Make.Bar(high: 12m, low: 9m, close: 11m));
        Assert.False(vortex.IsInitialized);

        vortex.Update(Make.Bar(high: 13m, low: 10m, close: 12m));
        Assert.True(vortex.IsInitialized);
        Check.Close(8m / 6m, vortex.PlusVi);
        Check.Close(3m / 6m, vortex.MinusVi);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(14)]
    public void Values_match_the_naive_reference_on_the_bar_series(int period)
    {
        (decimal?[] plus, decimal?[] minus) = NaiveVortex(Series.Bars, period);
        VortexIndicator vortex = new(period);

        for (int i = 0; i < Series.Bars.Length; i++)
        {
            vortex.Update(Make.Bar(Series.Bars[i]));
            Assert.Equal(plus[i].HasValue, vortex.IsInitialized);
            if (plus[i] is { } wantPlus && minus[i] is { } wantMinus)
            {
                Check.Close(wantPlus, vortex.PlusVi, because: $"PlusVi index {i}");
                Check.Close(wantMinus, vortex.MinusVi, because: $"MinusVi index {i}");
            }
        }
    }

    [Fact]
    public void It_becomes_initialized_after_period_transitions()
    {
        VortexIndicator vortex = new(4);
        Assert.False(vortex.HasInputs);

        for (int i = 1; i <= 4; i++)
        {
            vortex.Update(Make.Bar(high: 11m + i, low: 9m + i, close: 10m + i));
            Assert.True(vortex.HasInputs);
            Assert.False(vortex.IsInitialized, $"after {i} bars");
            Assert.Equal(0m, vortex.PlusVi);
            Assert.Equal(0m, vortex.MinusVi);
        }

        vortex.Update(Make.Bar(high: 16m, low: 14m, close: 15m));
        Assert.True(vortex.IsInitialized);
    }

    [Fact]
    public void Flat_zero_range_bars_report_zero()
    {
        VortexIndicator vortex = new(3);
        for (int i = 0; i < 4; i++)
        {
            vortex.Update(Make.Bar(high: 50m, low: 50m, close: 50m));
        }

        Assert.True(vortex.IsInitialized);
        Assert.Equal(0m, vortex.PlusVi);
        Assert.Equal(0m, vortex.MinusVi);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void A_period_below_one_is_rejected(int period)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new VortexIndicator(period));
    }

    [Fact]
    public void Reset_forgets_the_previous_bar()
    {
        VortexIndicator vortex = new(2);
        vortex.Update(Make.Bar(high: 1001m, low: 999m, close: 1000m));
        vortex.Update(Make.Bar(high: 1002m, low: 1000m, close: 1001m));
        vortex.Update(Make.Bar(high: 1003m, low: 1001m, close: 1002m));

        vortex.Reset();

        Assert.False(vortex.HasInputs);
        Assert.False(vortex.IsInitialized);
        Assert.Equal(0m, vortex.PlusVi);
        Assert.Equal(0m, vortex.MinusVi);

        vortex.Update(Make.Bar(high: 10m, low: 8m, close: 9m));
        vortex.Update(Make.Bar(high: 12m, low: 9m, close: 11m));
        vortex.Update(Make.Bar(high: 13m, low: 10m, close: 12m));

        Assert.True(vortex.IsInitialized);
        Check.Close(8m / 6m, vortex.PlusVi);
        Check.Close(3m / 6m, vortex.MinusVi);
    }

    private static (decimal?[] Plus, decimal?[] Minus) NaiveVortex(Ohlcv[] bars, int period)
    {
        decimal?[] plusOut = new decimal?[bars.Length];
        decimal?[] minusOut = new decimal?[bars.Length];
        decimal[] plusVm = new decimal[bars.Length];
        decimal[] minusVm = new decimal[bars.Length];
        decimal[] tr = new decimal[bars.Length];

        for (int i = 1; i < bars.Length; i++)
        {
            plusVm[i] = Math.Abs(bars[i].High - bars[i - 1].Low);
            minusVm[i] = Math.Abs(bars[i].Low - bars[i - 1].High);
            tr[i] = Math.Max(
                bars[i].High - bars[i].Low,
                Math.Max(Math.Abs(bars[i].High - bars[i - 1].Close), Math.Abs(bars[i].Low - bars[i - 1].Close)));
        }

        for (int i = period; i < bars.Length; i++)
        {
            decimal pSum = 0m;
            decimal mSum = 0m;
            decimal trSum = 0m;
            for (int j = i - period + 1; j <= i; j++)
            {
                pSum += plusVm[j];
                mSum += minusVm[j];
                trSum += tr[j];
            }

            plusOut[i] = trSum == 0m ? 0m : pSum / trSum;
            minusOut[i] = trSum == 0m ? 0m : mSum / trSum;
        }

        return (plusOut, minusOut);
    }
}
