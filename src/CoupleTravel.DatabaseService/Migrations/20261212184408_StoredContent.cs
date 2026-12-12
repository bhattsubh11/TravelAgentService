using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoupleTravel.DatabaseService.Migrations
{
    /// <inheritdoc />
    public partial class StoredContent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CollectionRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Trigger = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CountriesJson = table.Column<string>(type: "jsonb", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LeaseToken = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Searches = table.Column<int>(type: "integer", nullable: false),
                    ItemsAdded = table.Column<int>(type: "integer", nullable: false),
                    ItemsRepeated = table.Column<int>(type: "integer", nullable: false),
                    ItemsDeleted = table.Column<int>(type: "integer", nullable: false),
                    HasLiveItems = table.Column<bool>(type: "boolean", nullable: false),
                    ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollectionRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ContentItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    Url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    UrlKey = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    TitleKey = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: true),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Snippet = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Query = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FirstSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IsMock = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContentItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SearchUsage",
                columns: table => new
                {
                    Month = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SearchUsage", x => x.Month);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CollectionRuns_Trigger_StartedAt",
                table: "CollectionRuns",
                columns: new[] { "Trigger", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ContentItems_Country_TitleKey",
                table: "ContentItems",
                columns: new[] { "Country", "TitleKey" });

            migrationBuilder.CreateIndex(
                name: "IX_ContentItems_Country_UrlKey",
                table: "ContentItems",
                columns: new[] { "Country", "UrlKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContentItems_LastSeenAt",
                table: "ContentItems",
                column: "LastSeenAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CollectionRuns");

            migrationBuilder.DropTable(
                name: "ContentItems");

            migrationBuilder.DropTable(
                name: "SearchUsage");
        }
    }
}
