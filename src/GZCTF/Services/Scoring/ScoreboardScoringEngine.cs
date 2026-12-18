using GZCTF.Models.Request.Game;

namespace GZCTF.Services.Scoring;

public static class ScoreboardScoringEngine
{
    public const string TotalTimelineKey = "total";

    public static string ComponentTimelineKey(Guid componentId) => $"component:{componentId:D}";

    public static decimal RoundScore(decimal value, int digits = 2) =>
        Math.Round(value, Math.Clamp(digits, 0, 4), MidpointRounding.AwayFromZero);

    public static decimal CalculateWeightedScore(
        decimal rawScore,
        ScoreFormulaMode formulaMode,
        decimal weight,
        decimal? denominator,
        int roundingDigits = 2,
        bool clampNegativeToZero = true,
        bool capToWeight = false)
    {
        switch (formulaMode)
        {
            case ScoreFormulaMode.Excluded:
                return 0m;

            case ScoreFormulaMode.LinearWeight:
                return RoundScore(rawScore * weight, roundingDigits);

            case ScoreFormulaMode.FixedMaxNormalized:
            {
                if (denominator is null || denominator.Value <= 0m)
                    return 0m;

                var effRaw = clampNegativeToZero ? Math.Max(rawScore, 0m) : rawScore;
                return RoundScore(effRaw * weight / denominator.Value, roundingDigits);
            }

            case ScoreFormulaMode.MaxNormalized:
            {
                if (denominator is null || denominator.Value <= 0m)
                    return 0m;

                var effRaw = clampNegativeToZero ? Math.Max(rawScore, 0m) : rawScore;
                var weighted = RoundScore(effRaw * weight / denominator.Value, roundingDigits);
                if (capToWeight && weighted > weight)
                    weighted = RoundScore(weight, roundingDigits);
                return weighted;
            }

            default:
                return 0m;
        }
    }

    public static ScoreboardComputationOutput Compute(ScoreboardComputationInput input)
    {
        var activeComponents = input.Components
            .Where(c => !c.IsArchived)
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.CreatedAt)
            .ToList();

        var ctfComponent = activeComponents.FirstOrDefault(c => c.Kind == ScoreComponentKind.CtfChallenges);
        if (ctfComponent is null)
        {
            ctfComponent = GameScoreComponent.CreateDefaultCtf(input.GameId);
            if (input.TotalScoreMode == TotalScoreMode.LegacySum)
            {
                ctfComponent.Name = "CTF得分";
                ctfComponent.FormulaMode = ScoreFormulaMode.LinearWeight;
                ctfComponent.Weight = 1m;
                ctfComponent.ShowOnScoreboard = false;
            }
            activeComponents.Insert(0, ctfComponent);
        }

        var primarySortComponent = activeComponents.FirstOrDefault(c => c.Id == input.PrimarySortComponentId)
            ?? ctfComponent;
        var defaultTimelineComponent = activeComponents.FirstOrDefault(c => c.Id == input.DefaultTimelineComponentId)
            ?? ctfComponent;

        var activeComponentIdSet = activeComponents.Select(c => c.Id).ToHashSet();
        var manualSums = new Dictionary<(int TeamId, Guid ComponentId), decimal>();
        var allNonVoidAdjustmentSumsByTeam = new Dictionary<int, decimal>();

        foreach (var adj in input.Adjustments)
        {
            allNonVoidAdjustmentSumsByTeam[adj.TeamId] =
                allNonVoidAdjustmentSumsByTeam.GetValueOrDefault(adj.TeamId) + adj.Delta;

            if (!activeComponentIdSet.Contains(adj.ComponentId))
                continue;

            var key = (adj.TeamId, adj.ComponentId);
            manualSums[key] = manualSums.GetValueOrDefault(key) + adj.Delta;
        }

        // Build per-team raw scores for every active component
        var teamRawScores = new Dictionary<int, Dictionary<Guid, decimal>>(input.Items.Count);
        foreach (var item in input.Items.Values)
        {
            var map = new Dictionary<Guid, decimal>(activeComponents.Count);
            var ctfRaw = input.CtfRawScoreByParticipantId.GetValueOrDefault(item.ParticipantId);
            foreach (var comp in activeComponents)
            {
                map[comp.Id] = comp.Kind == ScoreComponentKind.CtfChallenges
                    ? ctfRaw
                    : manualSums.GetValueOrDefault((item.Id, comp.Id));
            }
            teamRawScores[item.Id] = map;
        }

        // Determine teams eligible for overall ranking (null division => RankOverall = true)
        var overallEligibleTeamIds = new HashSet<int>();
        foreach (var item in input.Items.Values)
        {
            var division = item.DivisionId is { } divId ? input.Divisions.GetValueOrDefault(divId) : null;
            if (input.HasRankOverallPermission(division))
                overallEligibleTeamIds.Add(item.Id);
        }

        // Compute contest-wide raw stats for EVERY active component across overall-eligible teams
        // MAX_RAW lower-bounded at 0m (prevents negative/negative = positive!); MIN_RAW & AVG_RAW true values (0 if no eligible teams)
        var statsByCompId = new Dictionary<Guid, FormulaComponentStats>(activeComponents.Count);
        var statsByKey = new Dictionary<string, FormulaComponentStats>(StringComparer.OrdinalIgnoreCase);

        foreach (var comp in activeComponents)
        {
            decimal maxRaw = 0m;
            decimal minRaw = 0m;
            decimal sumRaw = 0m;
            var hasEligible = overallEligibleTeamIds.Count > 0;
            var first = true;

            foreach (var teamId in overallEligibleTeamIds)
            {
                var raw = teamRawScores[teamId][comp.Id];
                if (raw > maxRaw) maxRaw = raw;
                if (first || raw < minRaw)
                {
                    minRaw = raw;
                    first = false;
                }
                sumRaw += raw;
            }

            var avgRaw = hasEligible ? sumRaw / overallEligibleTeamIds.Count : 0m;
            var fullScore = comp.Kind == ScoreComponentKind.CtfChallenges && comp.MaxScore is null
                ? input.StaticEnabledChallengeScoreSum
                : (comp.MaxScore ?? 0m);

            var stat = new FormulaComponentStats(comp.Key, comp.Name, maxRaw, minRaw, avgRaw, fullScore);
            statsByCompId[comp.Id] = stat;
            statsByKey[comp.Key] = stat;
        }

        // Compile custom formula when in CustomFormula mode
        var customRoundingDigits = Math.Clamp(input.CustomFormulaRoundingDigits, 0, 4);
        CompiledScoreFormula? compiledFormula = null;
        IReadOnlySet<string> formulaReferencedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (input.TotalScoreMode == TotalScoreMode.CustomFormula && !string.IsNullOrWhiteSpace(input.CustomTotalFormula))
        {
            var activeKeySet = new HashSet<string>(activeComponents.Select(c => c.Key), StringComparer.OrdinalIgnoreCase);
            var parsed = ScoreFormulaEngine.Parse(input.CustomTotalFormula, activeKeySet);
            if (parsed.IsValid && parsed.Formula is not null)
            {
                compiledFormula = parsed.Formula;
                formulaReferencedKeys = parsed.ReferencedKeys;
            }
        }

        var effectiveFormulaByCompId = new Dictionary<Guid, ScoreFormulaMode>(activeComponents.Count);
        var effectiveWeightByCompId = new Dictionary<Guid, decimal>(activeComponents.Count);
        var effectiveDenomByCompId = new Dictionary<Guid, decimal?>(activeComponents.Count);
        var includedInTotalByCompId = new Dictionary<Guid, bool>(activeComponents.Count);
        var metaByCompId = new Dictionary<Guid, ScoreComponentMeta>(activeComponents.Count);
        var internalMetas = new List<InternalScoreComponentMeta>(activeComponents.Count);

        foreach (var comp in activeComponents)
        {
            var stat = statsByCompId[comp.Id];
            ScoreFormulaMode effectiveMode;
            decimal effectiveWeight;
            bool included;
            bool referencedByFormula = formulaReferencedKeys.Contains(comp.Key);

            if (input.TotalScoreMode == TotalScoreMode.Disabled)
            {
                effectiveMode = ScoreFormulaMode.Excluded;
                effectiveWeight = comp.Weight;
                included = false;
            }
            else if (input.TotalScoreMode == TotalScoreMode.LegacySum)
            {
                effectiveMode = ScoreFormulaMode.LinearWeight;
                effectiveWeight = 1m;
                included = true;
            }
            else if (input.TotalScoreMode == TotalScoreMode.CustomFormula)
            {
                effectiveMode = ScoreFormulaMode.Excluded;
                effectiveWeight = comp.Weight;
                included = referencedByFormula;
            }
            else
            {
                effectiveMode = comp.FormulaMode;
                effectiveWeight = comp.Weight;
                included = comp.FormulaMode != ScoreFormulaMode.Excluded;
            }

            decimal? denominator = null;
            if (input.TotalScoreMode == TotalScoreMode.CustomFormula)
            {
                denominator = stat.MaxRaw;
            }
            else if (included && effectiveMode == ScoreFormulaMode.MaxNormalized)
            {
                denominator = stat.MaxRaw;
            }
            else if (included && effectiveMode == ScoreFormulaMode.FixedMaxNormalized)
            {
                denominator = comp.Kind == ScoreComponentKind.CtfChallenges && comp.MaxScore is null
                    ? input.StaticEnabledChallengeScoreSum
                    : comp.MaxScore;
            }

            effectiveFormulaByCompId[comp.Id] = effectiveMode;
            effectiveWeightByCompId[comp.Id] = effectiveWeight;
            effectiveDenomByCompId[comp.Id] = denominator;
            includedInTotalByCompId[comp.Id] = included;

            metaByCompId[comp.Id] = new ScoreComponentMeta
            {
                Id = comp.Id,
                Key = comp.Key,
                Name = comp.Name,
                Kind = comp.Kind,
                FormulaMode = effectiveMode,
                Weight = effectiveWeight,
                MaxScore = comp.MaxScore,
                EffectiveDenominator = denominator,
                RoundingDigits = comp.RoundingDigits,
                ShowOnScoreboard = comp.ShowOnScoreboard,
                IncludedInTotal = included,
                EnableZeroDayPreset = comp.EnableZeroDayPreset,
                SortOrder = comp.SortOrder,
                TieBreakOrder = comp.TieBreakOrder,
                TieBreakMetric = comp.TieBreakMetric
            };

            internalMetas.Add(new InternalScoreComponentMeta
            {
                Id = comp.Id,
                Key = comp.Key,
                Name = comp.Name,
                Kind = comp.Kind,
                FormulaMode = effectiveMode,
                Weight = effectiveWeight,
                MaxScore = comp.MaxScore,
                EffectiveDenominator = denominator,
                MinRaw = stat.MinRaw,
                AvgRaw = stat.AvgRaw,
                FullScore = stat.FullScore,
                RoundingDigits = comp.RoundingDigits,
                ShowOnScoreboard = comp.ShowOnScoreboard,
                IncludedInTotal = included,
                ReferencedByFormula = referencedByFormula,
                SortOrder = comp.SortOrder,
                TieBreakOrder = comp.TieBreakOrder
            });
        }

        // Public component visibility:
        // - CustomFormula: STRICT ShowOnScoreboard == true (never leak formula-referenced hidden internal components!)
        // - Composite / Disabled / LegacySum: ShowOnScoreboard || IncludedInTotal
        var publicComponents = input.TotalScoreMode == TotalScoreMode.CustomFormula
            ? activeComponents.Where(c => c.ShowOnScoreboard).ToList()
            : activeComponents.Where(c => c.ShowOnScoreboard || includedInTotalByCompId[c.Id]).ToList();
        var publicComponentIds = publicComponents.Select(c => c.Id).ToHashSet();

        // Compute per-team component details, TotalScore, Score, ZeroDayScore
        var allTeamDetails = new Dictionary<int, Dictionary<Guid, ComponentScoreDetail>>(input.Items.Count);
        var zeroDayComponentIds = activeComponents
            .Where(c => c.EnableZeroDayPreset)
            .Select(c => c.Id)
            .ToHashSet();

        var anyDivByZero = false;
        var anyOverflow = false;

        foreach (var item in input.Items.Values)
        {
            var isOverallEligible = overallEligibleTeamIds.Contains(item.Id);
            var fullDetailMap = new Dictionary<Guid, ComponentScoreDetail>(activeComponents.Count);
            var publicDetailMap = new Dictionary<Guid, ComponentScoreDetail>(publicComponents.Count);
            var rawByKey = new Dictionary<string, decimal>(activeComponents.Count, StringComparer.OrdinalIgnoreCase);

            decimal totalSum = 0m;
            foreach (var comp in activeComponents)
            {
                var raw = teamRawScores[item.Id][comp.Id];
                rawByKey[comp.Key] = raw;

                var included = includedInTotalByCompId[comp.Id];
                var mode = effectiveFormulaByCompId[comp.Id];
                var weight = effectiveWeightByCompId[comp.Id];
                var denom = effectiveDenomByCompId[comp.Id];

                var weighted = 0m;
                if (input.TotalScoreMode != TotalScoreMode.CustomFormula && included)
                {
                    var capToWeight = mode == ScoreFormulaMode.MaxNormalized && !isOverallEligible;
                    weighted = CalculateWeightedScore(raw, mode, weight, denom, comp.RoundingDigits, comp.ClampNegativeToZero, capToWeight);
                    totalSum += weighted;
                }

                var detail = new ComponentScoreDetail
                {
                    RawScore = raw,
                    WeightedScore = weighted,
                    Denominator = input.TotalScoreMode == TotalScoreMode.CustomFormula ? null : denom,
                    IncludedInTotal = input.TotalScoreMode == TotalScoreMode.CustomFormula ? false : included
                };

                fullDetailMap[comp.Id] = detail;
                if (publicComponentIds.Contains(comp.Id))
                    publicDetailMap[comp.Id] = detail;
            }

            allTeamDetails[item.Id] = fullDetailMap;
            item.ComponentScores = publicDetailMap;

            if (input.TotalScoreMode == TotalScoreMode.LegacySum)
            {
                var ctfRaw = input.CtfRawScoreByParticipantId.GetValueOrDefault(item.ParticipantId);
                var adjSum = allNonVoidAdjustmentSumsByTeam.GetValueOrDefault(item.Id);
                item.ZeroDayScore = adjSum;
                item.TotalScore = ctfRaw + adjSum;
                item.Score = ctfRaw + adjSum;
            }
            else if (input.TotalScoreMode == TotalScoreMode.Composite)
            {
                item.ZeroDayScore = zeroDayComponentIds.Sum(cid => fullDetailMap[cid].RawScore);
                item.TotalScore = totalSum;
                item.Score = totalSum;
            }
            else if (input.TotalScoreMode == TotalScoreMode.CustomFormula)
            {
                item.ZeroDayScore = zeroDayComponentIds.Sum(cid => fullDetailMap[cid].RawScore);
                if (compiledFormula is not null)
                {
                    var eval = compiledFormula.Evaluate(new FormulaEvalContext(rawByKey, statsByKey, item.SolvedCount));
                    if (eval.DivisionByZeroOccurred) anyDivByZero = true;
                    if (eval.Overflowed) anyOverflow = true;
                    var rounded = RoundScore(eval.Value, customRoundingDigits);
                    item.TotalScore = rounded;
                    item.Score = rounded;
                }
                else
                {
                    item.TotalScore = 0m;
                    item.Score = 0m;
                }
            }
            else
            {
                item.ZeroDayScore = zeroDayComponentIds.Sum(cid => fullDetailMap[cid].RawScore);
                item.TotalScore = null;
                item.Score = fullDetailMap[primarySortComponent.Id].RawScore;
            }
        }

        // Sort items
        var tieBreakComponents = activeComponents
            .Where(c => c.TieBreakOrder.HasValue)
            .OrderBy(c => c.TieBreakOrder!.Value)
            .ThenBy(c => c.SortOrder)
            .ToList();

        var forceRawTieBreak = input.TotalScoreMode == TotalScoreMode.CustomFormula;

        List<ScoreboardItem> sortedItems;
        if (input.TotalScoreMode == TotalScoreMode.LegacySum)
        {
            sortedItems = input.Items.Values
                .OrderByDescending(i => i.Score)
                .ThenBy(i => i.LastSubmissionTime)
                .ToList();
        }
        else
        {
            sortedItems = input.Items.Values.ToList();
            sortedItems.Sort((a, b) => CompareItems(a, b, allTeamDetails, tieBreakComponents, forceRawTieBreak));
        }

        // Assign overall & division ranks
        var orderedItemsDict = new Dictionary<int, ScoreboardItem>(sortedItems.Count);
        var currentRank = 1;
        Dictionary<int, int> divRanks = [];
        Dictionary<int, HashSet<int>> topTeamsDefault = new() { [0] = [] };

        foreach (var item in sortedItems)
        {
            var division = item.DivisionId is { } divId ? input.Divisions.GetValueOrDefault(divId) : null;
            if (input.HasRankOverallPermission(division))
            {
                item.Rank = currentRank++;
                if (item.Rank <= 10)
                    topTeamsDefault[0].Add(item.Id);
            }

            if (division is not null)
            {
                if (divRanks.TryGetValue(division.Id, out var r))
                {
                    item.DivisionRank = r + 1;
                    divRanks[division.Id]++;
                    if (item.DivisionRank <= 10)
                        topTeamsDefault[division.Id].Add(item.Id);
                }
                else
                {
                    item.DivisionRank = 1;
                    divRanks[division.Id] = 1;
                    topTeamsDefault[division.Id] = [item.Id];
                }
            }

            orderedItemsDict[item.Id] = item;
        }

        // Group timeline events
        var ctfEventsByParticipant = input.CtfTimelineEvents
            .GroupBy(e => e.ParticipationId)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Time).ToList());

        var adjEventsByTeamAndComp = input.Adjustments
            .Where(a => activeComponentIdSet.Contains(a.ComponentId) && a.Delta != 0m)
            .GroupBy(a => (a.TeamId, a.ComponentId))
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.CreatedAt).ToList());

        var timelineComponents = activeComponents
            .Where(c => c.ShowOnScoreboard || c.Id == defaultTimelineComponent.Id)
            .ToList();

        var componentTimeLines = new Dictionary<string, Dictionary<int, List<TopTimeLine>>>();
        var componentTimeLineLabels = new Dictionary<string, string>();

        foreach (var comp in timelineComponents)
        {
            var key = ComponentTimelineKey(comp.Id);
            componentTimeLineLabels[key] = comp.Name;

            var topByDiv = SelectTopTeamsByMetric(
                sortedItems,
                input.Divisions,
                input.HasRankOverallPermission,
                item => allTeamDetails[item.Id][comp.Id].RawScore,
                input.TotalScoreMode == TotalScoreMode.LegacySum);

            var divTimelines = new Dictionary<int, List<TopTimeLine>>();
            foreach (var (divId, teamIds) in topByDiv)
            {
                var list = new List<TopTimeLine>(teamIds.Count);
                foreach (var tid in teamIds)
                {
                    var item = orderedItemsDict[tid];
                    List<(DateTimeOffset Time, decimal Delta)> events;
                    if (comp.Kind == ScoreComponentKind.CtfChallenges)
                    {
                        events = ctfEventsByParticipant.TryGetValue(item.ParticipantId, out var ctfEvs)
                            ? ctfEvs.Select(e => (e.Time, e.Delta)).ToList()
                            : [];
                    }
                    else
                    {
                        events = adjEventsByTeamAndComp.TryGetValue((item.Id, comp.Id), out var adjEvs)
                            ? adjEvs.Select(a => (a.CreatedAt, a.Delta)).ToList()
                            : [];
                    }

                    list.Add(new TopTimeLine
                    {
                        Id = item.Id,
                        Name = item.Name,
                        Items = BuildCumulativeTimeline(events, input.GameStartTimeUtc, input.Downsample)
                    });
                }
                divTimelines[divId] = list;
            }

            componentTimeLines[key] = divTimelines;
        }

        // Total timeline (when TotalScoreMode != Disabled)
        if (input.TotalScoreMode != TotalScoreMode.Disabled)
        {
            componentTimeLineLabels[TotalTimelineKey] = "总分";
            var includedComponents = activeComponents.Where(c => includedInTotalByCompId[c.Id]).ToList();
            var includedCompIdSet = includedComponents.Select(c => c.Id).ToHashSet();

            var totalDivTimelines = new Dictionary<int, List<TopTimeLine>>();
            foreach (var (divId, teamIds) in topTeamsDefault)
            {
                var list = new List<TopTimeLine>(teamIds.Count);
                foreach (var tid in teamIds)
                {
                    var item = orderedItemsDict[tid];
                    var isOverallEligible = overallEligibleTeamIds.Contains(item.Id);

                    if (input.TotalScoreMode == TotalScoreMode.LegacySum)
                    {
                        var events = new List<(DateTimeOffset Time, decimal Delta)>();
                        if (ctfEventsByParticipant.TryGetValue(item.ParticipantId, out var ctfEvs))
                            events.AddRange(ctfEvs.Select(e => (e.Time, e.Delta)));
                        foreach (var adj in input.Adjustments.Where(a => a.TeamId == item.Id && a.Delta != 0m))
                            events.Add((adj.CreatedAt, adj.Delta));

                        events.Sort((x, y) => x.Time.CompareTo(y.Time));
                        list.Add(new TopTimeLine
                        {
                            Id = item.Id,
                            Name = item.Name,
                            Items = BuildCumulativeTimeline(events, input.GameStartTimeUtc, input.Downsample, foldPreStart: false)
                        });
                    }
                    else if (input.TotalScoreMode == TotalScoreMode.CustomFormula)
                    {
                        var formulaEvents = new List<(DateTimeOffset Time, string Key, decimal Delta, bool IsFirstSolvedPair)>();
                        var needCtf = compiledFormula is not null &&
                                      (compiledFormula.ReferencedKeys.Contains(ctfComponent.Key) || compiledFormula.UsesSolvedCount);
                        if (needCtf && ctfEventsByParticipant.TryGetValue(item.ParticipantId, out var ctfEvs))
                        {
                            formulaEvents.AddRange(ctfEvs.Select(e => (e.Time, ctfComponent.Key, e.Delta, e.IsFirstSolvedPair)));
                        }

                        foreach (var comp in activeComponents.Where(c => c.Kind == ScoreComponentKind.ManualAdjustment))
                        {
                            if (compiledFormula is null || !compiledFormula.ReferencedKeys.Contains(comp.Key))
                                continue;
                            if (adjEventsByTeamAndComp.TryGetValue((item.Id, comp.Id), out var adjEvs))
                                formulaEvents.AddRange(adjEvs.Select(a => (a.CreatedAt, comp.Key, a.Delta, false)));
                        }

                        formulaEvents.Sort((x, y) => x.Time.CompareTo(y.Time));
                        list.Add(new TopTimeLine
                        {
                            Id = item.Id,
                            Name = item.Name,
                            Items = BuildCustomFormulaTotalTimeline(
                                formulaEvents,
                                compiledFormula,
                                statsByKey,
                                customRoundingDigits,
                                input.GameStartTimeUtc,
                                input.Downsample)
                        });
                    }
                    else
                    {
                        var typedEvents = new List<(DateTimeOffset Time, Guid CompId, decimal Delta)>();
                        if (includedCompIdSet.Contains(ctfComponent.Id) &&
                            ctfEventsByParticipant.TryGetValue(item.ParticipantId, out var ctfEvs))
                        {
                            typedEvents.AddRange(ctfEvs.Select(e => (e.Time, ctfComponent.Id, e.Delta)));
                        }

                        foreach (var comp in includedComponents.Where(c => c.Kind == ScoreComponentKind.ManualAdjustment))
                        {
                            if (adjEventsByTeamAndComp.TryGetValue((item.Id, comp.Id), out var adjEvs))
                                typedEvents.AddRange(adjEvs.Select(a => (a.CreatedAt, comp.Id, a.Delta)));
                        }

                        typedEvents.Sort((x, y) => x.Time.CompareTo(y.Time));
                        list.Add(new TopTimeLine
                        {
                            Id = item.Id,
                            Name = item.Name,
                            Items = BuildCompositeTotalTimeline(
                                typedEvents,
                                includedComponents,
                                effectiveFormulaByCompId,
                                effectiveWeightByCompId,
                                effectiveDenomByCompId,
                                isOverallEligible,
                                input.GameStartTimeUtc,
                                input.Downsample)
                        });
                    }
                }
                totalDivTimelines[divId] = list;
            }
            componentTimeLines[TotalTimelineKey] = totalDivTimelines;
        }

        var legacyTimelineKey = input.TotalScoreMode == TotalScoreMode.LegacySum
            ? TotalTimelineKey
            : ComponentTimelineKey(defaultTimelineComponent.Id);

        var legacyTimelines = componentTimeLines.TryGetValue(legacyTimelineKey, out var chosen)
            ? chosen.ToDictionary(kv => kv.Key, kv => (IEnumerable<TopTimeLine>)kv.Value)
            : new Dictionary<int, IEnumerable<TopTimeLine>>();

        var totalRoundingDigits = input.TotalScoreMode == TotalScoreMode.CustomFormula
            ? customRoundingDigits
            : 2;

        return new ScoreboardComputationOutput
        {
            OrderedItems = orderedItemsDict,
            PublicComponents = publicComponents.Select(c => metaByCompId[c.Id]).ToList(),
            InternalAllComponents = internalMetas,
            InternalAllTeamRawScores = teamRawScores,
            TotalScoreRoundingDigits = totalRoundingDigits,
            PrimarySortComponentId = primarySortComponent.Id,
            DefaultTimelineComponentId = defaultTimelineComponent.Id,
            LegacyTimelines = legacyTimelines,
            ComponentTimeLines = componentTimeLines,
            ComponentTimeLineLabels = componentTimeLineLabels,
            FormulaDivisionByZeroOccurred = anyDivByZero,
            FormulaOverflowOccurred = anyOverflow,
            FormulaReferencedKeys = formulaReferencedKeys.ToArray(),
            ComponentStatsByKey = statsByKey
        };
    }

    private static int CompareItems(
        ScoreboardItem a,
        ScoreboardItem b,
        Dictionary<int, Dictionary<Guid, ComponentScoreDetail>> details,
        List<GameScoreComponent> tieBreakComponents,
        bool forceRawTieBreak)
    {
        var cmp = b.Score.CompareTo(a.Score);
        if (cmp != 0)
            return cmp;

        foreach (var comp in tieBreakComponents)
        {
            var da = details[a.Id][comp.Id];
            var db = details[b.Id][comp.Id];
            var useRaw = forceRawTieBreak || comp.TieBreakMetric == TieBreakMetric.Raw;
            var va = useRaw ? da.RawScore : da.WeightedScore;
            var vb = useRaw ? db.RawScore : db.WeightedScore;
            cmp = vb.CompareTo(va);
            if (cmp != 0)
                return cmp;
        }

        var ta = a.LastSubmissionTime == DateTimeOffset.MinValue ? DateTimeOffset.MaxValue : a.LastSubmissionTime;
        var tb = b.LastSubmissionTime == DateTimeOffset.MinValue ? DateTimeOffset.MaxValue : b.LastSubmissionTime;
        cmp = ta.CompareTo(tb);
        if (cmp != 0)
            return cmp;

        return a.Id.CompareTo(b.Id);
    }

    private static Dictionary<int, List<int>> SelectTopTeamsByMetric(
        List<ScoreboardItem> allItems,
        Dictionary<int, DivisionItem> divisions,
        Func<DivisionItem?, bool> hasRankOverall,
        Func<ScoreboardItem, decimal> metricSelector,
        bool legacyMinTimeOrder)
    {
        var sorted = allItems.ToList();
        sorted.Sort((a, b) =>
        {
            var cmp = metricSelector(b).CompareTo(metricSelector(a));
            if (cmp != 0) return cmp;
            if (legacyMinTimeOrder)
                return a.LastSubmissionTime.CompareTo(b.LastSubmissionTime);

            var ta = a.LastSubmissionTime == DateTimeOffset.MinValue ? DateTimeOffset.MaxValue : a.LastSubmissionTime;
            var tb = b.LastSubmissionTime == DateTimeOffset.MinValue ? DateTimeOffset.MaxValue : b.LastSubmissionTime;
            cmp = ta.CompareTo(tb);
            return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
        });

        var result = new Dictionary<int, List<int>> { [0] = [] };
        foreach (var item in sorted)
        {
            var division = item.DivisionId is { } divId ? divisions.GetValueOrDefault(divId) : null;
            if (hasRankOverall(division) && result[0].Count < 10)
                result[0].Add(item.Id);

            if (division is not null)
            {
                if (!result.TryGetValue(division.Id, out var divList))
                {
                    divList = [];
                    result[division.Id] = divList;
                }
                if (divList.Count < 10)
                    divList.Add(item.Id);
            }
        }
        return result;
    }

    private static List<TimeLine> BuildCumulativeTimeline(
        List<(DateTimeOffset Time, decimal Delta)> events,
        DateTimeOffset gameStartUtc,
        Func<List<TimeLine>, List<TimeLine>> downsample,
        bool foldPreStart = true)
    {
        if (events.Count == 0)
            return [];

        var timeline = new List<TimeLine>(events.Count);
        decimal cumulative = 0m;

        if (foldPreStart)
        {
            var hasPreStart = false;
            var idx = 0;
            while (idx < events.Count && events[idx].Time <= gameStartUtc)
            {
                cumulative += events[idx].Delta;
                hasPreStart = true;
                idx++;
            }

            if (hasPreStart)
                timeline.Add(new TimeLine { Time = gameStartUtc, Score = cumulative });

            for (; idx < events.Count; idx++)
            {
                cumulative += events[idx].Delta;
                timeline.Add(new TimeLine { Time = events[idx].Time, Score = cumulative });
            }
        }
        else
        {
            foreach (var e in events)
            {
                cumulative += e.Delta;
                timeline.Add(new TimeLine { Time = e.Time, Score = cumulative });
            }
        }

        return downsample(timeline);
    }

    private static List<TimeLine> BuildCompositeTotalTimeline(
        List<(DateTimeOffset Time, Guid CompId, decimal Delta)> events,
        List<GameScoreComponent> includedComponents,
        Dictionary<Guid, ScoreFormulaMode> modes,
        Dictionary<Guid, decimal> weights,
        Dictionary<Guid, decimal?> denoms,
        bool isOverallEligible,
        DateTimeOffset gameStartUtc,
        Func<List<TimeLine>, List<TimeLine>> downsample)
    {
        if (events.Count == 0)
            return [];

        var runningRaw = includedComponents.ToDictionary(c => c.Id, _ => 0m);
        var timeline = new List<TimeLine>(events.Count);

        decimal EvalTotal()
        {
            decimal total = 0m;
            foreach (var comp in includedComponents)
            {
                var mode = modes[comp.Id];
                var cap = mode == ScoreFormulaMode.MaxNormalized && !isOverallEligible;
                total += CalculateWeightedScore(
                    runningRaw[comp.Id],
                    mode,
                    weights[comp.Id],
                    denoms[comp.Id],
                    comp.RoundingDigits,
                    comp.ClampNegativeToZero,
                    cap);
            }
            return total;
        }

        var idx = 0;
        var hasPreStart = false;
        while (idx < events.Count && events[idx].Time <= gameStartUtc)
        {
            runningRaw[events[idx].CompId] = runningRaw.GetValueOrDefault(events[idx].CompId) + events[idx].Delta;
            hasPreStart = true;
            idx++;
        }

        if (hasPreStart)
            timeline.Add(new TimeLine { Time = gameStartUtc, Score = EvalTotal() });

        for (; idx < events.Count; idx++)
        {
            var e = events[idx];
            runningRaw[e.CompId] = runningRaw.GetValueOrDefault(e.CompId) + e.Delta;
            timeline.Add(new TimeLine { Time = e.Time, Score = EvalTotal() });
        }

        return downsample(timeline);
    }

    private static List<TimeLine> BuildCustomFormulaTotalTimeline(
        List<(DateTimeOffset Time, string Key, decimal Delta, bool IsFirstSolvedPair)> events,
        CompiledScoreFormula? compiledFormula,
        Dictionary<string, FormulaComponentStats> statsByKey,
        int roundingDigits,
        DateTimeOffset gameStartUtc,
        Func<List<TimeLine>, List<TimeLine>> downsample)
    {
        if (compiledFormula is null)
            return [];

        var runningRaw = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var runningSolved = 0;
        var timeline = new List<TimeLine>(events.Count + 1);

        decimal EvalTotal()
        {
            var outcome = compiledFormula.Evaluate(new FormulaEvalContext(runningRaw, statsByKey, runningSolved));
            return RoundScore(outcome.Value, roundingDigits);
        }

        var idx = 0;
        var hasPreStart = false;
        while (idx < events.Count && events[idx].Time <= gameStartUtc)
        {
            var e = events[idx];
            runningRaw[e.Key] = runningRaw.GetValueOrDefault(e.Key) + e.Delta;
            if (e.IsFirstSolvedPair) runningSolved++;
            hasPreStart = true;
            idx++;
        }

        var initialScore = EvalTotal();
        // Unified non-zero start rule: emit [gameStartUtc, initialScore] whenever pre-start events occurred OR formula has non-zero baseline (e.g. 10 + ctf)
        if (hasPreStart || initialScore != 0m)
            timeline.Add(new TimeLine { Time = gameStartUtc, Score = initialScore });

        for (; idx < events.Count; idx++)
        {
            var e = events[idx];
            runningRaw[e.Key] = runningRaw.GetValueOrDefault(e.Key) + e.Delta;
            if (e.IsFirstSolvedPair) runningSolved++;
            timeline.Add(new TimeLine { Time = e.Time, Score = EvalTotal() });
        }

        return downsample(timeline);
    }
}

public readonly record struct AdjustmentScoreRecord(
    int TeamId,
    Guid ComponentId,
    decimal Delta,
    DateTimeOffset CreatedAt);

public readonly record struct CtfTimelineRecord(
    int ParticipationId,
    DateTimeOffset Time,
    decimal Delta,
    bool IsFirstSolvedPair = false);

public class ScoreboardComputationInput
{
    public required int GameId { get; init; }
    public required TotalScoreMode TotalScoreMode { get; init; }
    public Guid? PrimarySortComponentId { get; init; }
    public Guid? DefaultTimelineComponentId { get; init; }
    public string? CustomTotalFormula { get; init; }
    public int CustomFormulaRoundingDigits { get; init; } = 2;
    public required DateTimeOffset GameStartTimeUtc { get; init; }
    public required decimal StaticEnabledChallengeScoreSum { get; init; }
    public required List<GameScoreComponent> Components { get; init; }
    public required Dictionary<int, ScoreboardItem> Items { get; init; }
    public required Dictionary<int, DivisionItem> Divisions { get; init; }
    public required Dictionary<int, decimal> CtfRawScoreByParticipantId { get; init; }
    public required List<AdjustmentScoreRecord> Adjustments { get; init; }
    public required List<CtfTimelineRecord> CtfTimelineEvents { get; init; }
    public required Func<DivisionItem?, bool> HasRankOverallPermission { get; init; }
    public required Func<List<TimeLine>, List<TimeLine>> Downsample { get; init; }
}

public class ScoreboardComputationOutput
{
    public required Dictionary<int, ScoreboardItem> OrderedItems { get; init; }
    public required List<ScoreComponentMeta> PublicComponents { get; init; }
    public required List<InternalScoreComponentMeta> InternalAllComponents { get; init; }
    public required Dictionary<int, Dictionary<Guid, decimal>> InternalAllTeamRawScores { get; init; }
    public required int TotalScoreRoundingDigits { get; init; }
    public required Guid PrimarySortComponentId { get; init; }
    public required Guid DefaultTimelineComponentId { get; init; }
    public required Dictionary<int, IEnumerable<TopTimeLine>> LegacyTimelines { get; init; }
    public required Dictionary<string, Dictionary<int, List<TopTimeLine>>> ComponentTimeLines { get; init; }
    public required Dictionary<string, string> ComponentTimeLineLabels { get; init; }
    public bool FormulaDivisionByZeroOccurred { get; init; }
    public bool FormulaOverflowOccurred { get; init; }
    public string[] FormulaReferencedKeys { get; init; } = [];
    public Dictionary<string, FormulaComponentStats> ComponentStatsByKey { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}
