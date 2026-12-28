using System.Diagnostics.CodeAnalysis;
using CsvHelper;
using Finance.Net.Models.DataHub;

namespace Finance.Net.Mappings;

[ExcludeFromCodeCoverage]
[CsvRecordMap(typeof(Sp500Instrument))]
internal partial class SP500InstrumentMapping
{
    [CsvColumn("Symbol")]
    public string? Symbol { get; set; }

    [CsvColumn("Name")]
    public string? Name { get; set; }

    [CsvColumn("Sector")]
    public string? Sector { get; set; }

    [CsvColumn("Price", Optional = true)]
    public double? Price { get; set; }

    [CsvColumn("Price/Earnings", Optional = true)]
    public double? PriceEarnings { get; set; }

    [CsvColumn("Dividend Yield", Optional = true)]
    public double? DividendYield { get; set; }

    [CsvColumn("Earnings/Share", Optional = true)]
    public double? EarningsShare { get; set; }

    [CsvColumn("52 Week Low", Optional = true)]
    public double? FiftyTwoWeekLow { get; set; }

    [CsvColumn("52 Week High", Optional = true)]
    public double? FiftyTwoWeekHigh { get; set; }

    [CsvColumn("Market Cap", Optional = true)]
    public long? MarketCap { get; set; }

    [CsvColumn("EBITDA", Optional = true)]
    public long? EBITDA { get; set; }

    [CsvColumn("Price/Sales", Optional = true)]
    public double? PriceSales { get; set; }

    [CsvColumn("Price/Book", Optional = true)]
    public double? PriceBook { get; set; }
}
