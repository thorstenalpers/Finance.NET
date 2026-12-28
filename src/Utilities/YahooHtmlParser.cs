using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.XPath;
using Finance.Net.Enums;
using Finance.Net.Exceptions;
using Finance.Net.Models.Yahoo;
using Microsoft.Extensions.Logging;

namespace Finance.Net.Utilities;

/// <inheritdoc />
internal static class YahooHtmlParser
{
    private static readonly Dictionary<string, string> FinancialTableProperties = new()
    {
        ["Operating Income/Expenses"] = nameof(FinancialReport.OperatingExpense),
        ["Total Operating Profit/Loss"] = nameof(FinancialReport.OperatingIncome),
        ["Total Net Finance Income/Expense"] = nameof(FinancialReport.NetNonOperatingInterestIncomeExpense),
        ["Provision for Income Tax"] = nameof(FinancialReport.TaxProvision),
        ["Net Income Available to Common Stockholders"] = nameof(FinancialReport.NetIncomeCommonStockholders),
        ["Diluted Net Income Available to Common Stockholders"] = nameof(FinancialReport.DilutedNIAvailableToComStockholders),
        ["Net Income after Non-Controlling/Minority Interests"] = nameof(FinancialReport.NetIncomeFromContinuingAndDiscontinuedOperation),
        ["Basic Weighted Average Shares Outstanding"] = nameof(FinancialReport.BasicAverageShares),
        ["Diluted Weighted Average Shares Outstanding"] = nameof(FinancialReport.DilutedAverageShares),
    };

    // The table shows these as negative amounts, FinancialReport holds them as positive ones.
    private static readonly HashSet<string> FinancialTableExpenses =
    [
        nameof(FinancialReport.CostOfRevenue),
        nameof(FinancialReport.OperatingExpense),
        nameof(FinancialReport.TaxProvision),
    ];

    // Profile and Summary have no required field, so without this an unexpected page - a
    // consent interstitial above all - parses as "well-formed but empty" and stops being retried.
    private static void EnsureQuotePage(IHtmlDocument document, string page)
    {
        if (document.Body.SelectSingleNode("//section/h1") is null)
        {
            throw new FinanceNetException($"Yahoo did not return the {page} page");
        }
    }

    public static Profile ParseProfile(IHtmlDocument document)
    {
        EnsureQuotePage(document, "profile");
        var descriptionElement = document.Body.SelectSingleNode("//section[@data-testid='description' or header/h3[contains(text(), 'Description') or contains(text(), 'Summary')]]/p");
        var cntEmployeesElement = document.Body.SelectSingleNode("//dt[contains(text(), 'Employees')]/following-sibling::dd");
        var industryElement = document.Body.SelectSingleNode("//dt[contains(text(), 'Industry')]/following-sibling::a");
        var sectorElement = document.Body.SelectSingleNode("//dt[contains(text(), 'Sector')]/following-sibling::dd/a");
        var phoneElement = document.Body.SelectSingleNode("//a[@aria-label='phone number']");
        var websiteElement = document.Body.SelectSingleNode("//a[@aria-label='website link']");
        var addressElements = document.Body.SelectNodes("//div[contains(@class, 'address')]/div");
        var addressNameElement = document.Body.SelectSingleNode("//div[contains(@class, 'address')]/../../..//h3");

        var description = descriptionElement?.TextContent?.Trim();
        var cntEmployees = cntEmployeesElement?.TextContent?.Replace(",", "").Replace("-", "")?.Trim();
        var industry = industryElement?.TextContent?.Trim();
        var sector = sectorElement?.TextContent?.Trim();
        var phone = phoneElement?.TextContent;
        var website = websiteElement?.TextContent?.Trim();
        var addressLocation = addressElements.IsNullOrEmpty() ? null : string.Join("\n", addressElements.Select(div => div.TextContent.Trim()));
        var addressName = addressNameElement?.TextContent?.Trim();
        var address = string.IsNullOrEmpty(addressName) ? addressLocation : addressName + "\n" + addressLocation;
        var cntEmployeesNumber = Helper.ParseLong(cntEmployees);

        var result = new Profile
        {
            Description = description,
            CntEmployees = cntEmployeesNumber,
            Industry = industry,
            Sector = sector,
            Adress = address,
            Phone = phone,
            Website = website
        };

        var isNullObj = Helper.AreAllPropertiesNull(result);
        return isNullObj ? throw new FinanceNetNoDataException("No profile data in Yahoo response") : result;
    }

    public static List<Record> ParseHistoryRecords<T>(IHtmlDocument document, ILogger<T> logger)
    {
        var records = new List<Record>();
        var expectedHeaderSet = new HashSet<string>(["Date", "Open", "High", "Low", "Close", "Adj Close", "Volume"]);
        var headerMap = new Dictionary<string, int>();

        var table = document.QuerySelector("table.table") ?? throw new FinanceNetException("table is null");
        var headers = table.QuerySelectorAll("thead th")
              .Select(th =>
              {
                  th.QuerySelectorAll("span").ToList().ForEach(span => span.Remove());
                  return th.TextContent.Trim();
              })
              .ToList();
        for (var i = 0; i < headers.Count; i++)
        {
            headerMap[headers[i]] = i;
        }
        if (!expectedHeaderSet.IsSubsetOf(headerMap.Keys))
        {
            // An empty range drops the price columns and renders a single error cell instead.
            var bodyCells = table.QuerySelectorAll("tbody td");
            if (bodyCells.Length == 1 && bodyCells.First().ClassList.Contains("error"))
            {
                return records;
            }
            throw new FinanceNetException("Headers are missing");
        }

        foreach (var row in table.QuerySelectorAll("tbody tr"))
        {
            var cells = row.QuerySelectorAll("td").Select(td => td.TextContent.Trim()).ToArray();

            if (cells.Length == 7)
            {
                var dateString = cells[headerMap["Date"]];
                var openString = cells[headerMap["Open"]];
                var highString = cells[headerMap["High"]];
                var lowString = cells[headerMap["Low"]];
                var closeString = cells[headerMap["Close"]];
                var adjCloseString = cells[headerMap["Adj Close"]];
                var volumeString = cells[headerMap["Volume"]];

                var date = Helper.ParseDate(dateString);
                var open = Helper.ParseDecimal(openString);
                var high = Helper.ParseDecimal(highString);
                var low = Helper.ParseDecimal(lowString);
                var close = Helper.ParseDecimal(closeString);
                var adjClose = Helper.ParseDecimal(adjCloseString);
                var volume = Helper.ParseLong(volumeString);

                if (date == null)
                {
                    logger.LogWarning("invalid date {DateString}", dateString);
                    continue;
                }

                records.Add(new Record
                {
                    Date = date.Value,
                    Open = open,
                    High = high,
                    Low = low,
                    Close = close,
                    AdjustedClose = adjClose,
                    Volume = volume
                });
            }
            else
            {
                logger.LogInformation("No records in row {Row}", row.TextContent);    // e.g. date + dividend (over all columns)
            }
        }
        return records.Count == 0 ? throw new FinanceNetNoDataException("No history records in Yahoo response") : records;
    }

    public static Dictionary<string, FinancialReport> ParseFinancialReports<T>(IHtmlDocument document, ILogger<T> logger)
    {
        var table = document.QuerySelector("table:has(tr[data-testid='data-table-v2-row'])");
        if (table != null)
        {
            return ParseFinancialTable(table, logger);
        }

        var result = new Dictionary<string, FinancialReport>();
        var headers = document
            .Body.SelectNodes("//div[contains(@class, 'tableHeader')]//div[contains(@class, 'column')]")
            .Select(header => header.TextContent.Trim())
            .Where(e => e != "Breakdown")
            .ToList();
        if (headers.Count == 0)
        {
            throw new FinanceNetException("no content");
        }

        headers.RemoveAll(e => e.Contains(" - "));// remove commercial column
        foreach (var header in headers)
        {
            result.Add(header, new FinancialReport());
        }

        var rows = document
            .Body.SelectNodes("//div[contains(@class, 'tableBody')]//div[contains(@class, 'row ')]")
            .ToList();

        foreach (var row in rows)
        {
            var columns = row.ChildNodes.QuerySelectorAll("div.column").Select(e => e.TextContent.Trim()).ToList();

            if (columns.Count != headers.Count + 1)
            {
                throw new FinanceNetException($"Unknown table format of html");
            }

            var rowTitle = columns[0];
            var values = columns.Skip(1).Select(Helper.ParseDecimal).ToList();

            var propertyName = rowTitle.Replace(" ", "").Replace("&", "And");
            var propertyInfo = typeof(FinancialReport).GetProperty(propertyName, BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);

            if (propertyInfo != null)
            {
                for (var i = 0; i < headers.Count; i++)
                {
                    var header = headers[i];
                    var value = values[i];
                    var report = result[header];
                    propertyInfo.SetValue(report, value);
                }
            }
            else
            {
                logger.LogWarning("Unknown row property {RowTitle}.", rowTitle);
            }
        }
        return result.IsNullOrEmpty() ? throw new FinanceNetNoDataException("No financial reports in Yahoo response") : result;
    }

    private static Dictionary<string, FinancialReport> ParseFinancialTable<T>(IElement table, ILogger<T> logger)
    {
        var periods = table.QuerySelectorAll("thead th").Skip(1).Select(e => e.TextContent.Trim()).ToList();
        var rows = table.QuerySelectorAll("tr[data-testid='data-table-v2-row']")
            .Select(row => row.QuerySelectorAll("td").Select(e => e.TextContent.Trim()).ToList())
            .ToList();
        if (rows.Any(row => row.Count != periods.Count + 1))
        {
            throw new FinanceNetException("Unknown table format of html");
        }

        // Yahoo serves either full figures in thousands or compact ones such as 81.46B; FinancialReport is in thousands.
        var isCompact = rows.Any(row => row.Skip(1).Any(e => e.Length > 0 && char.IsLetter(e[^1])));
        var reports = periods.ConvertAll(_ => new FinancialReport());

        foreach (var row in rows)
        {
            var propertyName = FinancialTableProperties.GetValueOrDefault(row[0]) ?? row[0].Replace(" ", "");
            var propertyInfo = typeof(FinancialReport).GetProperty(propertyName, BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);
            if (propertyInfo == null)
            {
                logger.LogDebug("Unknown row property {RowTitle}.", row[0]);
                continue;
            }

            var isPerShare = propertyInfo.Name is nameof(FinancialReport.BasicEPS) or nameof(FinancialReport.DilutedEPS);
            var factor = isCompact && !isPerShare ? 0.001m : 1m;
            if (FinancialTableExpenses.Contains(propertyInfo.Name))
            {
                factor = -factor;
            }
            for (var i = 0; i < periods.Count; i++)
            {
                propertyInfo.SetValue(reports[i], Helper.ParseDecimal(row[i + 1]) * factor);
            }
        }

        // The compact variant starts with the oldest year.
        var isOldestFirst = periods.Count > 0 && periods[^1] == "TTM";
        var result = periods.Zip(reports, (period, report) => (period, report));
        return (isOldestFirst ? result.Reverse() : result).ToDictionary(e => e.period, e => e.report);
    }

    private static INode? FindStatistic(IHtmlDocument document, string label)
    {
        return document.Body.SelectSingleNode($"//*[@data-testid='quote-statistics']//li[span[1][contains(., '{label}')]]/span[2]");
    }

    public static Summary ParseSummary<T>(IHtmlDocument document, ILogger<T> logger)
    {
        EnsureQuotePage(document, "summary");
        var nameElement = document.Body.SelectSingleNode("//section/h1");
        var name = Helper.RemoveSymbolHeader(nameElement?.TextContent?.Trim());

        var askElement = FindStatistic(document, "Ask");
        var askStr = askElement?.TextContent?.Trim();
        askStr = askStr == null ? null : Regex.Replace(askStr, @"\s*x\s*[0-9 -]+", "", RegexOptions.None, TimeSpan.FromSeconds(30))?.Trim();  // remove "x 100" of e.g. "415.81 x 100"
        var ask = Helper.ParseDecimal(askStr);

        var avgVolumeElement = FindStatistic(document, "Avg. Volume");
        var avgVolume = Helper.ParseDecimal(avgVolumeElement?.TextContent?.Trim());

        var beta_5Y_MonthlyElement = FindStatistic(document, "Beta (5Y Monthly)");
        var beta_5Y_Monthly = Helper.ParseDecimal(beta_5Y_MonthlyElement?.TextContent?.Trim());

        var bidElement = FindStatistic(document, "Bid");
        var bidStr = bidElement?.TextContent?.Trim();
        bidStr = bidStr == null ? null : Regex.Replace(bidStr, @"\s*x\s*[0-9 -]+", "", RegexOptions.None, TimeSpan.FromSeconds(30))?.Trim();  // remove "x 100" of e.g. "415.81 x 100"
        var bid = Helper.ParseDecimal(bidStr);

        var daysRangeElement = FindStatistic(document, "s Range");
        var daysRange = daysRangeElement?.TextContent?.Trim()?.Split([" - "], StringSplitOptions.None);
        var daysRange_Min = daysRange?.Length == 2 ? Helper.ParseDecimal(daysRange.FirstOrDefault()) : null;
        var daysRange_Max = daysRange?.Length == 2 ? Helper.ParseDecimal(daysRange.LastOrDefault()) : null;

        var earningsDateElement = FindStatistic(document, "Earnings Date");
        var earningsDateStr = earningsDateElement?.TextContent?.Trim()?.Split([" - "], StringSplitOptions.None);
        var earningsDate = earningsDateStr == null || earningsDateStr.Length == 0 ? null : Helper.ParseDate(earningsDateStr.FirstOrDefault());

        var ePS_TTMElement = FindStatistic(document, "EPS (TTM)");
        var ePS_TTM = Helper.ParseDecimal(ePS_TTMElement?.TextContent?.Trim());

        var ex_DividendDateElement = FindStatistic(document, "Ex-Dividend Date");
        var ex_DividendDate = Helper.ParseDate(ex_DividendDateElement?.TextContent?.Replace("-", "")?.Trim());

        var forward_DividendAndYieldElement = FindStatistic(document, "Forward Dividend & Yield");
        var dividentAndYield = forward_DividendAndYieldElement?.TextContent?.Trim().Split([" "], StringSplitOptions.None)?.Select(e => e.Replace("(", "").Replace(")", "").Replace("%", ""));
        var forward_Dividend = dividentAndYield?.Count() == 2 ? Helper.ParseDecimal(dividentAndYield.FirstOrDefault()) : null;
        var forward_Yield = dividentAndYield?.Count() == 2 ? Helper.ParseDecimal(dividentAndYield.LastOrDefault()) : null;

        var marketCap_IntradayElement = FindStatistic(document, "Market Cap (intraday)");
        var marketCap_Intraday = Helper.ParseDecimal(marketCap_IntradayElement?.TextContent?.Trim());

        var marketTimeNoticeElement = document.Body.SelectSingleNode("//div[@slot='marketTimeNotice']");
        var marketTimeNotice = marketTimeNoticeElement?.TextContent?.Trim();

        var oneYearTargetEstElement = FindStatistic(document, "1y Target Est");
        var oneYearTargetEst = Helper.ParseDecimal(oneYearTargetEstElement?.TextContent?.Trim());

        var openElement = FindStatistic(document, "Open");
        var open = Helper.ParseDecimal(openElement?.TextContent?.Trim());

        var pE_Ratio_TTMElement = FindStatistic(document, "PE Ratio (TTM)");
        var pE_Ratio_TTM = Helper.ParseDecimal(pE_Ratio_TTMElement?.TextContent?.Trim());

        var previousCloseElement = FindStatistic(document, "Previous Close");
        var previousClose = Helper.ParseDecimal(previousCloseElement?.TextContent?.Trim());

        var volumeElement = FindStatistic(document, "Volume");
        var volume = Helper.ParseDecimal(volumeElement?.TextContent?.Trim());

        var weekRange52Element = FindStatistic(document, "52 Week Range");
        var weekRange52 = weekRange52Element?.TextContent?.Trim()?.Split([" - "], StringSplitOptions.None);
        var weekRange52_Min = weekRange52?.Length == 2 ? Helper.ParseDecimal(weekRange52.FirstOrDefault()) : null;
        var weekRange52_Max = weekRange52?.Length == 2 ? Helper.ParseDecimal(weekRange52.LastOrDefault()) : null;

        if (previousClose == null)
        {
            logger.LogWarning("invalid date {PreviousClose}", previousClose);
        }
        var summary = new Summary
        {
            Name = name,
            Ask = ask,
            AvgVolume = avgVolume,
            Beta_5Y_Monthly = beta_5Y_Monthly,
            Bid = bid,
            DaysRange_Max = daysRange_Max,
            DaysRange_Min = daysRange_Min,
            EarningsDate = earningsDate,
            EPS_TTM = ePS_TTM,
            Ex_DividendDate = ex_DividendDate,
            Forward_Dividend = forward_Dividend,
            Forward_Yield = forward_Yield,
            MarketCap_Intraday = marketCap_Intraday,
            MarketTimeNotice = marketTimeNotice,
            OneYearTargetEst = oneYearTargetEst,
            Open = open,
            PE_Ratio_TTM = pE_Ratio_TTM,
            PreviousClose = previousClose,
            Volume = volume,
            WeekRange52_Max = weekRange52_Max,
            WeekRange52_Min = weekRange52_Min
        };
        var isNullObj = Helper.AreAllPropertiesNull(summary);
        return isNullObj ? throw new FinanceNetNoDataException("No summary data in Yahoo response") : summary;
    }

    public static List<Instrument> ParseSymbols<T>(IHtmlDocument document, EInstrumentType type, ILogger<T> logger)
    {
        var instruments = new List<Instrument>();
        var expectedHeaderSet = new HashSet<string>(["Symbol"]);
        var headerMap = new Dictionary<string, int>();

        var table = document.QuerySelector("table") ?? throw new FinanceNetException("No table found");
        var headers = table.QuerySelectorAll("thead th")
              .Select(th =>
              {
                  th.QuerySelectorAll("span").ToList().ForEach(span => span.Remove());
                  return th.TextContent.Trim();
              })
              .ToList();
        for (var i = 0; i < headers.Count; i++)
        {
            headerMap[headers[i]] = i;
        }
        if (!expectedHeaderSet.IsSubsetOf(headerMap.Keys))
        {
            throw new FinanceNetException("Headers are missing");
        }

        foreach (var row in table.QuerySelectorAll("tbody tr"))
        {
            var cells = row.QuerySelectorAll("td").Select(td => td.TextContent.Trim()).ToArray();

            if (cells.Length >= 1)
            {
                var symbol = cells[headerMap["Symbol"]];
                if (symbol == null)
                {
                    logger.LogWarning("invalid symbol {Symbol}", symbol);
                    continue;
                }

                instruments.Add(new Instrument
                {
                    Symbol = symbol,
                    InstrumentType = type
                });
            }
            else
            {
                logger.LogWarning("Invalid row {Row}", row.TextContent);
            }
        }

        return instruments.Count == 0 ? throw new FinanceNetNoDataException($"No {type} symbols in Yahoo response") : instruments;
    }
}