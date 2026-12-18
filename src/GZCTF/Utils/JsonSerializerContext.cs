using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using GZCTF.Models.Internal;
using GZCTF.Models.Request.Account;
using GZCTF.Models.Request.Admin;
using GZCTF.Models.Request.Edit;
using GZCTF.Models.Request.Game;
using GZCTF.Models.Request.Info;
using GZCTF.Models.Response;
using GZCTF.Services.Scoring;
using GZCTF.Services.Container.Provider;
using Namotion.Reflection;
using NJsonSchema;
using NJsonSchema.Generation;
using NJsonSchema.Generation.TypeMappers;

namespace GZCTF.Utils;

[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(TaskStatus))]
[JsonSerializable(typeof(AnswerResult))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(HashSet<string>))]
[JsonSerializable(typeof(DockerRegistryOptions))]
[JsonSerializable(typeof(GameMetadata))]
[JsonSerializable(typeof(ExerciseMetadata))]
[JsonSerializable(typeof(RequestResponse))]
[JsonSerializable(typeof(RequestResponse<RegisterStatus>))]
[JsonSerializable(typeof(RequestResponse<bool>))]
[JsonSerializable(typeof(ProfileUserInfoModel))]
[JsonSerializable(typeof(ConfigEditModel))]
[JsonSerializable(typeof(ArrayResponse<UserInfoModel>))]
[JsonSerializable(typeof(ArrayResponse<TeamInfoModel>))]
[JsonSerializable(typeof(LogMessageModel[]))]
[JsonSerializable(typeof(WriteupInfoModel[]))]
[JsonSerializable(typeof(ArrayResponse<ContainerInstanceModel>))]
[JsonSerializable(typeof(ArrayResponse<LocalFile>))]
[JsonSerializable(typeof(List<LocalFile>))]
[JsonSerializable(typeof(PostDetailModel))]
[JsonSerializable(typeof(GameInfoModel))]
[JsonSerializable(typeof(ArrayResponse<GameInfoModel>))]
[JsonSerializable(typeof(GameNotice))]
[JsonSerializable(typeof(GameNotice[]))]
[JsonSerializable(typeof(ChallengeEditDetailModel))]
[JsonSerializable(typeof(ChallengeInfoModel[]))]
[JsonSerializable(typeof(ContainerInfoModel))]
[JsonSerializable(typeof(BasicGameInfoModel[]))]
[JsonSerializable(typeof(DetailedGameInfoModel))]
[JsonSerializable(typeof(ScoreboardModel))]
[JsonSerializable(typeof(TotalScoreMode))]
[JsonSerializable(typeof(ScoreComponentKind))]
[JsonSerializable(typeof(ScoreFormulaMode))]
[JsonSerializable(typeof(TieBreakMetric))]
[JsonSerializable(typeof(ScoreAdjustmentAuditAction))]
[JsonSerializable(typeof(ScoreSnapshotTrigger))]
[JsonSerializable(typeof(ScoreComponentMeta))]
[JsonSerializable(typeof(ComponentScoreDetail))]
[JsonSerializable(typeof(ComponentTimeLineGroup))]
[JsonSerializable(typeof(GameScoreConfigDto))]
[JsonSerializable(typeof(BuiltinFormulaPresetDto))]
[JsonSerializable(typeof(FormulaPreviewRequestModel))]
[JsonSerializable(typeof(FormulaPreviewResponseDto))]
[JsonSerializable(typeof(FormulaErrorDto))]
[JsonSerializable(typeof(FormulaGlobalStatDto))]
[JsonSerializable(typeof(FormulaPreviewTeamRowDto))]
[JsonSerializable(typeof(GameScoreConfigUpdateModel))]
[JsonSerializable(typeof(ScoreComponentDto))]
[JsonSerializable(typeof(ScoreComponentBriefDto))]
[JsonSerializable(typeof(ScoreComponentUpsertModel))]
[JsonSerializable(typeof(ScoreComponentReorderModel))]
[JsonSerializable(typeof(ScoreComponentArchiveModel))]
[JsonSerializable(typeof(ScoreAdjustmentDto))]
[JsonSerializable(typeof(ScoreAdjustmentListResponseDto))]
[JsonSerializable(typeof(ScoreAdjustmentCreateModel))]
[JsonSerializable(typeof(ScoreAdjustmentUpdateModel))]
[JsonSerializable(typeof(ScoreAdjustmentVoidModel))]
[JsonSerializable(typeof(ScoreAdjustmentAuditLogDto))]
[JsonSerializable(typeof(ScoreAdjustmentAuditLogDto[]))]
[JsonSerializable(typeof(ArrayResponse<ScoreAdjustmentAuditLogDto>))]
[JsonSerializable(typeof(ZeroDayBonusStatsDto))]
[JsonSerializable(typeof(TeamSearchResultDto[]))]
[JsonSerializable(typeof(TeamComponentScoreSummaryDto[]))]
[JsonSerializable(typeof(ScoreSnapshotSummaryDto))]
[JsonSerializable(typeof(ScoreSnapshotSummaryDto[]))]
[JsonSerializable(typeof(ScoreSnapshotDetailDto))]
[JsonSerializable(typeof(ScoreSnapshotCreateModel))]
[JsonSerializable(typeof(SnapshotComponentMeta[]))]
[JsonSerializable(typeof(SnapshotTeamRow[]))]
[JsonSerializable(typeof(GameEvent[]))]
[JsonSerializable(typeof(Submission[]))]
[JsonSerializable(typeof(CheatInfoModel[]))]
[JsonSerializable(typeof(ChallengeTrafficModel[]))]
[JsonSerializable(typeof(TeamTrafficModel[]))]
[JsonSerializable(typeof(FileRecord[]))]
[JsonSerializable(typeof(GameDetailModel))]
[JsonSerializable(typeof(ParticipationInfoModel[]))]
[JsonSerializable(typeof(ChallengeDetailModel))]
[JsonSerializable(typeof(FlagSubmitResponse))]
[JsonSerializable(typeof(SubmissionBlockedResponse))]
[JsonSerializable(typeof(SubmissionControlScope))]
[JsonSerializable(typeof(SubmissionControlLimitMode))]
[JsonSerializable(typeof(ChallengeSubmissionControlStatus))]
[JsonSerializable(typeof(SubmissionQuotaStatus))]
[JsonSerializable(typeof(SubmissionControlOverviewDto))]
[JsonSerializable(typeof(SubmissionControlLimitDto))]
[JsonSerializable(typeof(SubmissionControlTeamDetailDto))]
[JsonSerializable(typeof(SubmissionControlUpdateModel))]
[JsonSerializable(typeof(BasicWriteupInfoModel))]
[JsonSerializable(typeof(PostInfoModel[]))]
[JsonSerializable(typeof(ClientConfig))]
[JsonSerializable(typeof(ClientCaptchaInfoModel))]
[JsonSerializable(typeof(TeamInfoModel))]
[JsonSerializable(typeof(TeamInfoModel[]))]
[JsonSerializable(typeof(ApiToken))]
[JsonSerializable(typeof(ApiTokenResponse))]
[JsonSerializable(typeof(ApiToken[]))]
internal sealed partial class AppJsonSerializerContext : JsonSerializerContext;

public class DateTimeOffsetJsonConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number
            ? DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64())
            : reader.GetDateTimeOffset();

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.ToUnixTimeMilliseconds());
}

public class IPAddressJsonConverter : JsonConverter<IPAddress>
{
    public override IPAddress Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var str = reader.GetString();
        if (str == null || !IPAddress.TryParse(str, out var address))
            return IPAddress.Any;
        return address;
    }

    public override void Write(Utf8JsonWriter writer, IPAddress value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

public class OpenApiDateTimeOffsetToUIntMapper : ITypeMapper
{
    public void GenerateSchema(JsonSchema schema, TypeMapperContext context)
    {
        schema.Type = JsonObjectType.Integer;
        schema.Format = JsonFormatStrings.ULong;
    }

    public Type MappedType => typeof(DateTimeOffset);

    public bool UseReference => false;
}

public class OpenApiIPAddressToStringMapper : ITypeMapper
{
    public void GenerateSchema(JsonSchema schema, TypeMapperContext context) =>
        schema.Type = JsonObjectType.String;

    public Type MappedType => typeof(IPAddress);

    public bool UseReference => false;
}

// wait for https://github.com/RicoSuter/NJsonSchema/issues/1741
internal class GenericsSystemTextJsonReflectionService : SystemTextJsonReflectionService
{
    private static bool HasStringEnumConverter(ContextualType contextualType)
    {
        dynamic? jsonConverterAttribute = contextualType
            .GetContextOrTypeAttributes(true)?
            .FirstOrDefault(a => a.GetType().Name == "JsonConverterAttribute");

        if (jsonConverterAttribute == null ||
            !ObjectExtensions.HasProperty(jsonConverterAttribute, "ConverterType"))
            return false;

        if (jsonConverterAttribute?.ConverterType is Type converterType)
            return converterType.IsAssignableToTypeName("StringEnumConverter", TypeNameStyle.Name) ||
                   converterType.IsAssignableToTypeName("JsonStringEnumConverter`1", TypeNameStyle.Name) ||
                   converterType.IsAssignableToTypeName("System.Text.Json.Serialization.JsonStringEnumConverter",
                       TypeNameStyle.FullName);

        return false;
    }

    public override bool IsStringEnum(ContextualType contextualType, SystemTextJsonSchemaGeneratorSettings settings)
        => contextualType.TypeInfo.IsEnum && HasStringEnumConverter(contextualType);
}
