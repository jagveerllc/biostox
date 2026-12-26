using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using NpgsqlTypes;

#nullable disable

namespace Biostox.Infrastructure.Migrations.Intelligence
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.CreateTable(
                name: "AlertFeeds",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ViewId = table.Column<Guid>(type: "uuid", nullable: true),
                    Prefix = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertFeeds", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AssistantThreads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssistantThreads", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CatalogItems",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Website = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Organization = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    License = table.Column<string>(type: "character varying(1200)", maxLength: 1200, nullable: true),
                    Sources = table.Column<string>(type: "jsonb", nullable: false),
                    Enrichment = table.Column<string>(type: "jsonb", nullable: true),
                    Origin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ExternalIds = table.Column<string>(type: "jsonb", nullable: false),
                    Hidden = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    NormalizedWebsite = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    NormalizedName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SortName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, collation: "C"),
                    TagText = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    Tier = table.Column<int>(type: "integer", nullable: false),
                    SearchVector = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: true, computedColumnSql: "setweight(to_tsvector('simple'::regconfig, coalesce(\"Name\", '')), 'A') || setweight(to_tsvector('simple'::regconfig, coalesce(\"Organization\", '')), 'B') || setweight(to_tsvector('simple'::regconfig, coalesce(\"TagText\", '')), 'B') || setweight(to_tsvector('simple'::regconfig, coalesce(\"Description\", '')), 'C')", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CatalogItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CatalogSuggestions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubmittedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    CatalogId = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ItemId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CatalogSuggestions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CompanyFacts",
                columns: table => new
                {
                    Cik = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Facts = table.Column<string>(type: "jsonb", nullable: false),
                    RefreshedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyFacts", x => x.Cik);
                });

            migrationBuilder.CreateTable(
                name: "Developments",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Title = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Summary = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    Url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Publisher = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    SourceKey = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    NativeId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    EventDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsBackfill = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    FirstSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Facts = table.Column<string>(type: "jsonb", nullable: false),
                    Domains = table.Column<string[]>(type: "text[]", nullable: false),
                    EvidenceText = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    EvidenceKind = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    EvidenceLocator = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    License = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    ClassificationRevision = table.Column<int>(type: "integer", nullable: false),
                    Enrichment = table.Column<string>(type: "jsonb", nullable: true),
                    StructureIds = table.Column<string[]>(type: "text[]", nullable: false),
                    Companies = table.Column<string[]>(type: "text[]", nullable: false),
                    PlaceCount = table.Column<int>(type: "integer", nullable: false),
                    CellKeys = table.Column<string[]>(type: "text[]", nullable: false),
                    FacetKeys = table.Column<string[]>(type: "text[]", nullable: false),
                    SubjectText = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                    SearchVector = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: true, computedColumnSql: "setweight(to_tsvector('english'::regconfig, coalesce(\"Title\", '')), 'A') || setweight(to_tsvector('english'::regconfig, coalesce(\"Summary\", '')), 'B') || setweight(to_tsvector('english'::regconfig, coalesce(\"SubjectText\", '')), 'C')", stored: true),
                    StudyDue = table.Column<string>(type: "text", nullable: true, computedColumnSql: "CASE WHEN \"Kind\" = 'ClinicalStudy' THEN COALESCE(\"Facts\"->>'primaryCompletionDate', \"Facts\"->>'completionDate') END", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Developments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FeedMarkers",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeenUpTo = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeedMarkers", x => new { x.WorkspaceId, x.UserId });
                });

            migrationBuilder.CreateTable(
                name: "Follows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetKind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TargetId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Label = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Follows", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "IngestionAiUsage",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Tokens = table.Column<long>(type: "bigint", nullable: false),
                    Calls = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IngestionAiUsage", x => x.Day);
                });

            migrationBuilder.CreateTable(
                name: "Issuers",
                columns: table => new
                {
                    Symbol = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Exchange = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IdentitySourceUrl = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Cik = table.Column<string>(type: "character(10)", fixedLength: true, maxLength: 10, nullable: true),
                    Aliases = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Issuers", x => x.Symbol);
                });

            migrationBuilder.CreateTable(
                name: "PlaceCells",
                columns: table => new
                {
                    CellKey = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Label = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Latitude = table.Column<double>(type: "double precision", nullable: false),
                    Longitude = table.Column<double>(type: "double precision", nullable: false),
                    Places = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlaceCells", x => x.CellKey);
                });

            migrationBuilder.CreateTable(
                name: "PublicationNotices",
                columns: table => new
                {
                    Pmid = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Warning = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    FirstSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicationNotices", x => new { x.Pmid, x.Warning });
                });

            migrationBuilder.CreateTable(
                name: "SavedViews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    NormalizedName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Query = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedViews", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SourceStates",
                columns: table => new
                {
                    Key = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Cursor = table.Column<string>(type: "text", nullable: true),
                    LeaseOwner = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    LeaseExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastSuccessAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    BackfilledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ItemCount = table.Column<int>(type: "integer", nullable: false),
                    NextRunAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SourceStates", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "Subjects",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Label = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    NormalizedLabel = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subjects", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AssistantRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ThreadId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Question = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Context = table.Column<string>(type: "jsonb", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Answer = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Citations = table.Column<string>(type: "jsonb", nullable: false),
                    StepLog = table.Column<string>(type: "jsonb", nullable: false),
                    Steps = table.Column<int>(type: "integer", nullable: false),
                    ModelCalls = table.Column<int>(type: "integer", nullable: false),
                    PromptTokens = table.Column<long>(type: "bigint", nullable: false),
                    OutputTokens = table.Column<long>(type: "bigint", nullable: false),
                    ModelProvider = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ModelName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssistantRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssistantRuns_AssistantThreads_ThreadId",
                        column: x => x.ThreadId,
                        principalTable: "AssistantThreads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CatalogMemberships",
                columns: table => new
                {
                    ItemId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    CatalogId = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Ordinal = table.Column<int>(type: "integer", nullable: false),
                    Tags = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CatalogMemberships", x => new { x.ItemId, x.CatalogId });
                    table.ForeignKey(
                        name: "FK_CatalogMemberships_CatalogItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "CatalogItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DevelopmentChanges",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    DevelopmentId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    DetectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Field = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Before = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    After = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DevelopmentChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DevelopmentChanges_Developments_DevelopmentId",
                        column: x => x.DevelopmentId,
                        principalTable: "Developments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DevelopmentPlaces",
                columns: table => new
                {
                    DevelopmentId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Ordinal = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Latitude = table.Column<double>(type: "double precision", nullable: false),
                    Longitude = table.Column<double>(type: "double precision", nullable: false),
                    Role = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Context = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Locator = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Precision = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    PlaceKey = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    CellKey = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DevelopmentPlaces", x => new { x.DevelopmentId, x.Ordinal });
                    table.ForeignKey(
                        name: "FK_DevelopmentPlaces_Developments_DevelopmentId",
                        column: x => x.DevelopmentId,
                        principalTable: "Developments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DevelopmentStructures",
                columns: table => new
                {
                    DevelopmentId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    StructureId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Basis = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Role = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Context = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Explanation = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Locator = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    MatchedText = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DevelopmentStructures", x => new { x.DevelopmentId, x.StructureId, x.Basis });
                    table.ForeignKey(
                        name: "FK_DevelopmentStructures_Developments_DevelopmentId",
                        column: x => x.DevelopmentId,
                        principalTable: "Developments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EnrichmentAttempts",
                columns: table => new
                {
                    DevelopmentId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Outcome = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AttemptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnrichmentAttempts", x => x.DevelopmentId);
                    table.ForeignKey(
                        name: "FK_EnrichmentAttempts_Developments_DevelopmentId",
                        column: x => x.DevelopmentId,
                        principalTable: "Developments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FeedReviews",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    DevelopmentId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    IsChange = table.Column<bool>(type: "boolean", nullable: false),
                    ReviewedThrough = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeedReviews", x => new { x.WorkspaceId, x.UserId, x.DevelopmentId, x.IsChange });
                    table.ForeignKey(
                        name: "FK_FeedReviews_Developments_DevelopmentId",
                        column: x => x.DevelopmentId,
                        principalTable: "Developments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StudyPublications",
                columns: table => new
                {
                    DevelopmentId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Pmid = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Journal = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    PublishedOn = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    Doi = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    FirstSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudyPublications", x => new { x.DevelopmentId, x.Pmid });
                    table.ForeignKey(
                        name: "FK_StudyPublications_Developments_DevelopmentId",
                        column: x => x.DevelopmentId,
                        principalTable: "Developments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DevelopmentIssuers",
                columns: table => new
                {
                    DevelopmentId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Symbol = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Role = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SourceUrl = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Locator = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Basis = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DevelopmentIssuers", x => new { x.DevelopmentId, x.Symbol });
                    table.ForeignKey(
                        name: "FK_DevelopmentIssuers_Developments_DevelopmentId",
                        column: x => x.DevelopmentId,
                        principalTable: "Developments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DevelopmentIssuers_Issuers_Symbol",
                        column: x => x.Symbol,
                        principalTable: "Issuers",
                        principalColumn: "Symbol",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MarketBars",
                columns: table => new
                {
                    Symbol = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Close = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MarketBars", x => new { x.Symbol, x.Date });
                    table.ForeignKey(
                        name: "FK_MarketBars_Issuers_Symbol",
                        column: x => x.Symbol,
                        principalTable: "Issuers",
                        principalColumn: "Symbol",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MarketQuotes",
                columns: table => new
                {
                    Symbol = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Price = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    Change = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    ChangePercent = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    AsOf = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RefreshedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MarketQuotes", x => x.Symbol);
                    table.ForeignKey(
                        name: "FK_MarketQuotes_Issuers_Symbol",
                        column: x => x.Symbol,
                        principalTable: "Issuers",
                        principalColumn: "Symbol",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DevelopmentSubjects",
                columns: table => new
                {
                    DevelopmentId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    SubjectId = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Relation = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DevelopmentSubjects", x => new { x.DevelopmentId, x.SubjectId, x.Relation });
                    table.ForeignKey(
                        name: "FK_DevelopmentSubjects_Developments_DevelopmentId",
                        column: x => x.DevelopmentId,
                        principalTable: "Developments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DevelopmentSubjects_Subjects_SubjectId",
                        column: x => x.SubjectId,
                        principalTable: "Subjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AlertFeeds_TokenHash",
                table: "AlertFeeds",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AlertFeeds_WorkspaceId_UserId",
                table: "AlertFeeds",
                columns: new[] { "WorkspaceId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertFeeds_WorkspaceId_ViewId",
                table: "AlertFeeds",
                columns: new[] { "WorkspaceId", "ViewId" });

            migrationBuilder.CreateIndex(
                name: "IX_AssistantRuns_Status_CreatedAt",
                table: "AssistantRuns",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AssistantRuns_ThreadId_CreatedAt",
                table: "AssistantRuns",
                columns: new[] { "ThreadId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AssistantRuns_UserId_CreatedAt",
                table: "AssistantRuns",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AssistantRuns_WorkspaceId_CreatedAt",
                table: "AssistantRuns",
                columns: new[] { "WorkspaceId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AssistantThreads_UpdatedAt",
                table: "AssistantThreads",
                column: "UpdatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_AssistantThreads_WorkspaceId_UserId_UpdatedAt",
                table: "AssistantThreads",
                columns: new[] { "WorkspaceId", "UserId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CatalogItems_Name",
                table: "CatalogItems",
                column: "Name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_CatalogItems_NormalizedName",
                table: "CatalogItems",
                column: "NormalizedName")
                .Annotation("Npgsql:IndexMethod", "hash");

            migrationBuilder.CreateIndex(
                name: "IX_CatalogItems_NormalizedWebsite",
                table: "CatalogItems",
                column: "NormalizedWebsite")
                .Annotation("Npgsql:IndexMethod", "hash");

            migrationBuilder.CreateIndex(
                name: "IX_CatalogItems_SearchVector",
                table: "CatalogItems",
                column: "SearchVector")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_CatalogItems_Tier_SortName_Id",
                table: "CatalogItems",
                columns: new[] { "Tier", "SortName", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CatalogMemberships_CatalogId",
                table: "CatalogMemberships",
                column: "CatalogId");

            migrationBuilder.CreateIndex(
                name: "IX_CatalogMemberships_Tags",
                table: "CatalogMemberships",
                column: "Tags")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_CatalogSuggestions_Status_CreatedAt_Id",
                table: "CatalogSuggestions",
                columns: new[] { "Status", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CatalogSuggestions_SubmittedBy_CreatedAt",
                table: "CatalogSuggestions",
                columns: new[] { "SubmittedBy", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CatalogSuggestions_WorkspaceId",
                table: "CatalogSuggestions",
                column: "WorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_DevelopmentChanges_DetectedAt",
                table: "DevelopmentChanges",
                column: "DetectedAt",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_DevelopmentChanges_DevelopmentId_DetectedAt",
                table: "DevelopmentChanges",
                columns: new[] { "DevelopmentId", "DetectedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DevelopmentIssuers_Symbol",
                table: "DevelopmentIssuers",
                column: "Symbol");

            migrationBuilder.CreateIndex(
                name: "IX_DevelopmentPlaces_CellKey_Label",
                table: "DevelopmentPlaces",
                columns: new[] { "CellKey", "Label" })
                .Annotation("Npgsql:IndexInclude", new[] { "Latitude", "Longitude" });

            migrationBuilder.CreateIndex(
                name: "IX_DevelopmentPlaces_PlaceKey",
                table: "DevelopmentPlaces",
                column: "PlaceKey");

            migrationBuilder.CreateIndex(
                name: "IX_Developments_EventDate_Id",
                table: "Developments",
                columns: new[] { "EventDate", "Id" },
                descending: new[] { true, false })
                .Annotation("Npgsql:IndexInclude", new[] { "FacetKeys", "CellKeys" });

            migrationBuilder.CreateIndex(
                name: "IX_Developments_FacetKeys",
                table: "Developments",
                column: "FacetKeys")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_Developments_FirstSeenAt_Id",
                table: "Developments",
                columns: new[] { "FirstSeenAt", "Id" },
                descending: new[] { true, false });

            migrationBuilder.CreateIndex(
                name: "IX_Developments_SearchVector",
                table: "Developments",
                column: "SearchVector")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_Developments_SourceKey_NativeId",
                table: "Developments",
                columns: new[] { "SourceKey", "NativeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Developments_StudyDue_Id",
                table: "Developments",
                columns: new[] { "StudyDue", "Id" },
                filter: "\"StudyDue\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DevelopmentStructures_StructureId",
                table: "DevelopmentStructures",
                column: "StructureId");

            migrationBuilder.CreateIndex(
                name: "IX_DevelopmentSubjects_SubjectId_DevelopmentId",
                table: "DevelopmentSubjects",
                columns: new[] { "SubjectId", "DevelopmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_FeedReviews_DevelopmentId",
                table: "FeedReviews",
                column: "DevelopmentId");

            migrationBuilder.CreateIndex(
                name: "IX_FeedReviews_UserId",
                table: "FeedReviews",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Follows_WorkspaceId_TargetKind_TargetId",
                table: "Follows",
                columns: new[] { "WorkspaceId", "TargetKind", "TargetId" });

            migrationBuilder.CreateIndex(
                name: "IX_Follows_WorkspaceId_UserId_TargetKind_TargetId",
                table: "Follows",
                columns: new[] { "WorkspaceId", "UserId", "TargetKind", "TargetId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Issuers_Cik",
                table: "Issuers",
                column: "Cik");

            migrationBuilder.CreateIndex(
                name: "IX_SavedViews_WorkspaceId_NormalizedName",
                table: "SavedViews",
                columns: new[] { "WorkspaceId", "NormalizedName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StudyPublications_FirstSeenAt",
                table: "StudyPublications",
                column: "FirstSeenAt");

            migrationBuilder.CreateIndex(
                name: "IX_Subjects_Label",
                table: "Subjects",
                column: "Label")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_Subjects_NormalizedLabel",
                table: "Subjects",
                column: "NormalizedLabel");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AlertFeeds");

            migrationBuilder.DropTable(
                name: "AssistantRuns");

            migrationBuilder.DropTable(
                name: "CatalogMemberships");

            migrationBuilder.DropTable(
                name: "CatalogSuggestions");

            migrationBuilder.DropTable(
                name: "CompanyFacts");

            migrationBuilder.DropTable(
                name: "DevelopmentChanges");

            migrationBuilder.DropTable(
                name: "DevelopmentIssuers");

            migrationBuilder.DropTable(
                name: "DevelopmentPlaces");

            migrationBuilder.DropTable(
                name: "DevelopmentStructures");

            migrationBuilder.DropTable(
                name: "DevelopmentSubjects");

            migrationBuilder.DropTable(
                name: "EnrichmentAttempts");

            migrationBuilder.DropTable(
                name: "FeedMarkers");

            migrationBuilder.DropTable(
                name: "FeedReviews");

            migrationBuilder.DropTable(
                name: "Follows");

            migrationBuilder.DropTable(
                name: "IngestionAiUsage");

            migrationBuilder.DropTable(
                name: "MarketBars");

            migrationBuilder.DropTable(
                name: "MarketQuotes");

            migrationBuilder.DropTable(
                name: "PlaceCells");

            migrationBuilder.DropTable(
                name: "PublicationNotices");

            migrationBuilder.DropTable(
                name: "SavedViews");

            migrationBuilder.DropTable(
                name: "SourceStates");

            migrationBuilder.DropTable(
                name: "StudyPublications");

            migrationBuilder.DropTable(
                name: "AssistantThreads");

            migrationBuilder.DropTable(
                name: "CatalogItems");

            migrationBuilder.DropTable(
                name: "Subjects");

            migrationBuilder.DropTable(
                name: "Issuers");

            migrationBuilder.DropTable(
                name: "Developments");
        }
    }
}
