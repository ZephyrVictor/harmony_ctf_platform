using GZCTF.Models.Request.Game;
using Microsoft.Extensions.Localization;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace GZCTF.Utils;

public class ExcelHelper(IStringLocalizer<Program> localizer)
{
    private const string Empty = "<empty>";
    private const string Split = " / ";
    private const string Ignore = "-";
    private const string ZeroDayScoreHeader = "0day得分";

    private readonly string[] _baseScoreboardHeader =
    [
        localizer[nameof(Resources.Program.Header_Ranking)],
        localizer[nameof(Resources.Program.Header_Team)],
        localizer[nameof(Resources.Program.Header_Captain)],
        localizer[nameof(Resources.Program.Header_Member)],
        localizer[nameof(Resources.Program.Header_RealName)],
        localizer[nameof(Resources.Program.Header_Email)],
        localizer[nameof(Resources.Program.Header_StdNumber)],
        localizer[nameof(Resources.Program.Header_PhoneNumber)],
        localizer[nameof(Resources.Program.Header_SolvedNumber)],
        localizer[nameof(Resources.Program.Header_ScoringTime)]
    ];

    private readonly string[] _commonSubmissionHeader =
    [
        localizer[nameof(Resources.Program.Header_SubmitStatus)],
        localizer[nameof(Resources.Program.Header_SubmitTime)],
        localizer[nameof(Resources.Program.Header_Team)],
        localizer[nameof(Resources.Program.Header_User)],
        localizer[nameof(Resources.Program.Header_Challenge)],
        localizer[nameof(Resources.Program.Header_SubmitContent)],
        localizer[nameof(Resources.Program.Header_Email)]
    ];

    public MemoryStream GetScoreboardExcel(ScoreboardModel scoreboard)
    {
        if (scoreboard.Items.Values.FirstOrDefault()?.TeamInfo is null)
            throw new ArgumentException(localizer[nameof(Resources.Program.Scoreboard_TeamNotLoaded)]);

        var workbook = new XSSFWorkbook();
        var boardSheet = workbook.CreateSheet(localizer[nameof(Resources.Program.Scoreboard_Title)]);
        var headerStyle = GetHeaderStyle(workbook);
        var decimalStyle = GetDecimalStyle(workbook, "0.####");
        var totalFmt = scoreboard.TotalScoreRoundingDigits switch
        {
            0 => "0",
            1 => "0.0",
            3 => "0.000",
            4 => "0.0000",
            _ => "0.00"
        };
        var fixedTotalStyle = GetDecimalStyle(workbook, totalFmt);

        var (scoreColumns, challIds) = WriteBoardHeader(boardSheet, headerStyle, scoreboard);
        WriteBoardContent(boardSheet, scoreboard, scoreColumns, challIds, decimalStyle, fixedTotalStyle);

        var hasMetaComponents = scoreboard.InternalAllComponents.Count > 0 || scoreboard.ScoreComponents.Count > 0;
        if (scoreboard.TotalScoreMode is TotalScoreMode.Composite or TotalScoreMode.CustomFormula && hasMetaComponents)
            WriteCompositeMetaSheet(workbook, headerStyle, decimalStyle, scoreboard);

        var stream = new MemoryStream();
        workbook.Write(stream, true);
        return stream;
    }

    public MemoryStream GetSubmissionExcel(IEnumerable<Submission> submissions)
    {
        var workbook = new XSSFWorkbook();
        var subSheet = workbook.CreateSheet(localizer[nameof(Resources.Program.Scoreboard_AllSubmissions)]);
        var headerStyle = GetHeaderStyle(workbook);
        WriteSubmissionHeader(subSheet, headerStyle);
        WriteSubmissionContent(subSheet, submissions);

        var stream = new MemoryStream();
        workbook.Write(stream, true);
        return stream;
    }

    private static ICellStyle GetHeaderStyle(XSSFWorkbook workbook)
    {
        var style = workbook.CreateCellStyle();
        var boldFontStyle = workbook.CreateFont();

        boldFontStyle.IsBold = true;
        style.SetFont(boldFontStyle);
        style.BorderBottom = BorderStyle.Medium;
        style.VerticalAlignment = VerticalAlignment.Center;
        style.Alignment = HorizontalAlignment.Center;

        return style;
    }

    private static ICellStyle GetDecimalStyle(XSSFWorkbook workbook, string format)
    {
        var style = workbook.CreateCellStyle();
        var dataFormat = workbook.CreateDataFormat();
        style.DataFormat = dataFormat.GetFormat(format);
        return style;
    }

    private static void SetDecimalCell(IRow row, int colIndex, decimal value, ICellStyle style)
    {
        var cell = row.CreateCell(colIndex);
        cell.SetCellValue((double)value);
        cell.CellStyle = style;
    }

    private void WriteSubmissionHeader(ISheet sheet, ICellStyle style)
    {
        var row = sheet.CreateRow(0);
        var colIndex = 0;

        foreach (var col in _commonSubmissionHeader)
        {
            var cell = row.CreateCell(colIndex++);
            cell.SetCellValue(col);
            cell.CellStyle = style;
        }
    }

    private void WriteSubmissionContent(ISheet sheet, IEnumerable<Submission> submissions)
    {
        var rowIndex = 1;

        foreach (var item in submissions)
        {
            var colIndex = 0;
            var row = sheet.CreateRow(rowIndex);
            row.CreateCell(colIndex++).SetCellValue(item.Status.ToShortString(localizer));
            row.CreateCell(colIndex++).SetCellValue(item.SubmitTimeUtc.ToString("u"));
            row.CreateCell(colIndex++).SetCellValue(item.TeamName);
            row.CreateCell(colIndex++).SetCellValue(item.UserName);
            row.CreateCell(colIndex++).SetCellValue(item.ChallengeName);
            row.CreateCell(colIndex++).SetCellValue(item.Answer);
            row.CreateCell(colIndex).SetCellValue(item.User?.Email ?? string.Empty);

            rowIndex++;
        }
    }

    private sealed record ExportScoreColumn(string Header, Func<ScoreboardItem, decimal> ValueGetter, bool FixedTwoDecimals);

    private (List<ExportScoreColumn> ScoreColumns, int[] ChallIds) WriteBoardHeader(
        ISheet sheet,
        ICellStyle style,
        ScoreboardModel scoreboard)
    {
        var row = sheet.CreateRow(0);
        var colIndex = 0;
        var challIds = new List<int>();
        var withDiv = scoreboard.Divisions.Count > 0;

        foreach (var col in _baseScoreboardHeader)
        {
            var cell = row.CreateCell(colIndex++);
            cell.SetCellValue(col);
            cell.CellStyle = style;

            if (!withDiv || colIndex != 2)
                continue;

            cell = row.CreateCell(colIndex++);
            cell.SetCellValue(localizer[nameof(Resources.Program.Scoreboard_BelongingDivision)]);
            cell.CellStyle = style;
        }

        var scoreColumns = BuildScoreColumns(scoreboard);
        foreach (var col in scoreColumns)
        {
            var cell = row.CreateCell(colIndex++);
            cell.SetCellValue(col.Header);
            cell.CellStyle = style;
        }

        foreach (var type in scoreboard.Challenges)
            foreach (var chall in type.Value)
            {
                var cell = row.CreateCell(colIndex++);
                cell.SetCellValue(chall.Title);
                cell.CellStyle = style;
                challIds.Add(chall.Id);
            }

        return (scoreColumns, challIds.ToArray());
    }

    private List<ExportScoreColumn> BuildScoreColumns(ScoreboardModel scoreboard)
    {
        var cols = new List<ExportScoreColumn>();

        if (scoreboard.TotalScoreMode == TotalScoreMode.LegacySum)
        {
            cols.Add(new ExportScoreColumn(
                localizer[nameof(Resources.Program.Header_TotalScore)],
                item => item.Score,
                false));
            cols.Add(new ExportScoreColumn(
                ZeroDayScoreHeader,
                item => item.ZeroDayScore,
                false));
            return cols;
        }

        if (scoreboard.TotalScoreMode == TotalScoreMode.CustomFormula)
        {
            cols.Add(new ExportScoreColumn(
                localizer[nameof(Resources.Program.Header_TotalScore)],
                item => item.TotalScore ?? item.Score,
                true));

            if (scoreboard.InternalAllComponents.Count > 0)
            {
                foreach (var comp in scoreboard.InternalAllComponents.OrderBy(c => c.SortOrder))
                {
                    var compId = comp.Id;
                    var suffix = comp.ShowOnScoreboard ? "（原始分）" : "（内部原始分）";
                    cols.Add(new ExportScoreColumn(
                        $"{comp.Name}{suffix}",
                        item => scoreboard.InternalAllTeamRawScores.TryGetValue(item.Id, out var rm) && rm.TryGetValue(compId, out var v)
                            ? v
                            : (item.ComponentScores.TryGetValue(compId, out var d) ? d.RawScore : 0m),
                        false));
                }
            }
            else
            {
                foreach (var comp in scoreboard.ScoreComponents.OrderBy(c => c.SortOrder))
                {
                    var compId = comp.Id;
                    cols.Add(new ExportScoreColumn(
                        $"{comp.Name}（原始分）",
                        item => item.ComponentScores.TryGetValue(compId, out var d) ? d.RawScore : 0m,
                        false));
                }
            }
            return cols;
        }

        if (scoreboard.TotalScoreMode == TotalScoreMode.Composite)
        {
            cols.Add(new ExportScoreColumn(
                localizer[nameof(Resources.Program.Header_TotalScore)],
                item => item.TotalScore ?? item.Score,
                true));

            foreach (var comp in scoreboard.ScoreComponents.OrderBy(c => c.SortOrder))
            {
                var compId = comp.Id;
                cols.Add(new ExportScoreColumn(
                    $"{comp.Name}（原始分）",
                    item => item.ComponentScores.TryGetValue(compId, out var d) ? d.RawScore : 0m,
                    false));

                if (comp.IncludedInTotal)
                {
                    cols.Add(new ExportScoreColumn(
                        $"{comp.Name}（折算分/{comp.Weight:0.##}）",
                        item => item.ComponentScores.TryGetValue(compId, out var d) ? d.WeightedScore : 0m,
                        true));
                }
            }
            return cols;
        }

        // Disabled mode: export each visible component's raw score
        var visibleComps = scoreboard.ScoreComponents
            .Where(c => c.ShowOnScoreboard)
            .OrderBy(c => c.SortOrder)
            .ToList();

        if (visibleComps.Count == 0)
        {
            cols.Add(new ExportScoreColumn(
                localizer[nameof(Resources.Program.Header_TotalScore)],
                item => item.Score,
                false));
        }
        else
        {
            foreach (var comp in visibleComps)
            {
                var compId = comp.Id;
                cols.Add(new ExportScoreColumn(
                    comp.Name,
                    item => item.ComponentScores.TryGetValue(compId, out var d) ? d.RawScore : 0m,
                    false));
            }
        }

        return cols;
    }

    private static void WriteBoardContent(
        ISheet sheet,
        ScoreboardModel scoreboard,
        List<ExportScoreColumn> scoreColumns,
        int[] challIds,
        ICellStyle decimalStyle,
        ICellStyle fixedTwoStyle)
    {
        var rowIndex = 1;
        var withDiv = scoreboard.Divisions.Count > 0;

        foreach (var item in scoreboard.Items.Values)
        {
            var colIndex = 0;
            var row = sheet.CreateRow(rowIndex);

            if (item.Rank == 0)
                row.CreateCell(colIndex++).SetCellValue(Ignore);
            else
                row.CreateCell(colIndex++).SetCellValue(item.Rank);

            row.CreateCell(colIndex++).SetCellValue(item.Name);

            if (withDiv)
            {
                if (item.DivisionId is { } id && scoreboard.Divisions.TryGetValue(id, out var division))
                    row.CreateCell(colIndex++).SetCellValue(division.Name);
                else
                    row.CreateCell(colIndex++).SetCellValue(Ignore);
            }

            row.CreateCell(colIndex++).SetCellValue(TakeIfNotEmpty(item.TeamInfo?.Captain?.UserName));

            var members = item.Participants ?? [];

            row.CreateCell(colIndex++)
                .SetCellValue(string.Join(Split, members.Select(m => TakeIfNotEmpty(m.UserName))));
            row.CreateCell(colIndex++)
                .SetCellValue(string.Join(Split, members.Select(m => TakeIfNotEmpty(m.RealName))));
            row.CreateCell(colIndex++)
                .SetCellValue(string.Join(Split, members.Select(m => TakeIfNotEmpty(m.Email))));
            row.CreateCell(colIndex++)
                .SetCellValue(string.Join(Split, members.Select(m => TakeIfNotEmpty(m.StdNumber))));
            row.CreateCell(colIndex++)
                .SetCellValue(string.Join(Split, members.Select(m => TakeIfNotEmpty(m.PhoneNumber))));

            row.CreateCell(colIndex++).SetCellValue(item.SolvedCount);
            row.CreateCell(colIndex++).SetCellValue(item.LastSubmissionTime.ToString("u"));

            foreach (var col in scoreColumns)
                SetDecimalCell(row, colIndex++, col.ValueGetter(item), col.FixedTwoDecimals ? fixedTwoStyle : decimalStyle);

            foreach (var challId in challIds)
            {
                var chall = item.SolvedChallenges.SingleOrDefault(c => c.Id == challId);
                row.CreateCell(colIndex++).SetCellValue(chall?.Score ?? 0);
            }

            rowIndex++;
        }
    }

    private static void WriteCompositeMetaSheet(
        XSSFWorkbook workbook,
        ICellStyle headerStyle,
        ICellStyle decimalStyle,
        ScoreboardModel scoreboard)
    {
        var sheet = workbook.CreateSheet("计分参数与归一化基准");
        var rowIdx = 0;

        if (scoreboard.TotalScoreMode == TotalScoreMode.CustomFormula)
        {
            var r0 = sheet.CreateRow(rowIdx++);
            var k0 = r0.CreateCell(0);
            k0.SetCellValue("总分计算模式");
            k0.CellStyle = headerStyle;
            r0.CreateCell(1).SetCellValue("CustomFormula（类 Excel 自定义公式）");

            var r1 = sheet.CreateRow(rowIdx++);
            var k1 = r1.CreateCell(0);
            k1.SetCellValue("生效总分公式");
            k1.CellStyle = headerStyle;
            var rawFormula = (scoreboard.InternalCustomFormula ?? string.Empty).TrimStart('=');
            r1.CreateCell(1).SetCellValue(rawFormula);

            var r2 = sheet.CreateRow(rowIdx++);
            var k2 = r2.CreateCell(0);
            k2.SetCellValue("总分小数位数");
            k2.CellStyle = headerStyle;
            r2.CreateCell(1).SetCellValue(scoreboard.TotalScoreRoundingDigits);

            rowIdx++; // blank separator row
            var headers = new[] { "评分项名称", "Key", "类型", "公开展示", "被公式引用", "全场最高(MAX_RAW)", "全场最低(MIN_RAW)", "全场平均(AVG_RAW)", "固定满分(FULL)", "同分优先级" };
            var headerRow = sheet.CreateRow(rowIdx++);
            for (var i = 0; i < headers.Length; i++)
            {
                var cell = headerRow.CreateCell(i);
                cell.SetCellValue(headers[i]);
                cell.CellStyle = headerStyle;
            }

            foreach (var comp in scoreboard.InternalAllComponents.OrderBy(c => c.SortOrder))
            {
                var row = sheet.CreateRow(rowIdx++);
                row.CreateCell(0).SetCellValue(comp.Name);
                row.CreateCell(1).SetCellValue(comp.Key);
                row.CreateCell(2).SetCellValue(comp.Kind.ToString());
                row.CreateCell(3).SetCellValue(comp.ShowOnScoreboard ? "是" : "否");
                row.CreateCell(4).SetCellValue(comp.ReferencedByFormula ? "是" : "否");
                SetDecimalCell(row, 5, comp.EffectiveDenominator ?? 0m, decimalStyle);
                SetDecimalCell(row, 6, comp.MinRaw ?? 0m, decimalStyle);
                SetDecimalCell(row, 7, comp.AvgRaw ?? 0m, decimalStyle);
                SetDecimalCell(row, 8, comp.FullScore ?? 0m, decimalStyle);
                row.CreateCell(9).SetCellValue(comp.TieBreakOrder?.ToString() ?? Ignore);
            }
            return;
        }

        var compHeaders = new[] { "评分项名称", "Key", "类型", "计算公式", "权重", "设定满分", "有效分母(R_max/满分)", "小数位数", "计入总分", "同分优先级" };
        var compHeaderRow = sheet.CreateRow(rowIdx++);
        for (var i = 0; i < compHeaders.Length; i++)
        {
            var cell = compHeaderRow.CreateCell(i);
            cell.SetCellValue(compHeaders[i]);
            cell.CellStyle = headerStyle;
        }

        foreach (var comp in scoreboard.ScoreComponents.OrderBy(c => c.SortOrder))
        {
            var row = sheet.CreateRow(rowIdx++);
            row.CreateCell(0).SetCellValue(comp.Name);
            row.CreateCell(1).SetCellValue(comp.Key);
            row.CreateCell(2).SetCellValue(comp.Kind.ToString());
            row.CreateCell(3).SetCellValue(comp.FormulaMode.ToString());
            SetDecimalCell(row, 4, comp.Weight, decimalStyle);
            if (comp.MaxScore is { } ms)
                SetDecimalCell(row, 5, ms, decimalStyle);
            else
                row.CreateCell(5).SetCellValue(Ignore);

            if (comp.EffectiveDenominator is { } denom)
                SetDecimalCell(row, 6, denom, decimalStyle);
            else
                row.CreateCell(6).SetCellValue(Ignore);

            row.CreateCell(7).SetCellValue(comp.RoundingDigits);
            row.CreateCell(8).SetCellValue(comp.IncludedInTotal ? "是" : "否");
            row.CreateCell(9).SetCellValue(comp.TieBreakOrder?.ToString() ?? Ignore);
        }
    }

    private static string TakeIfNotEmpty(string? str) => string.IsNullOrWhiteSpace(str) ? Empty : str;
}
