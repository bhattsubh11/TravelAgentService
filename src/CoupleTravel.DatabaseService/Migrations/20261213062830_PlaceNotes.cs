using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CoupleTravel.DatabaseService.Migrations
{
    /// <inheritdoc />
    public partial class PlaceNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReadState",
                table: "ContentItems",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AiCostUsd",
                table: "CollectionRuns",
                type: "numeric(8,4)",
                precision: 8,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "NotesAdded",
                table: "CollectionRuns",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "CollectionQuestions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    Question = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    IsPlanned = table.Column<bool>(type: "boolean", nullable: false),
                    ItemsAdded = table.Column<int>(type: "integer", nullable: false),
                    AskedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollectionQuestions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlaceNotes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    Place = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    PlaceKey = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    TagsJson = table.Column<string>(type: "jsonb", nullable: false),
                    Romance = table.Column<double>(type: "double precision", nullable: true),
                    DailyCostUsd = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    MonthsJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IsMock = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlaceNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlaceNotes_ContentItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "ContentItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CollectionQuestions_Country_AskedAt",
                table: "CollectionQuestions",
                columns: new[] { "Country", "AskedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PlaceNotes_Country_PlaceKey",
                table: "PlaceNotes",
                columns: new[] { "Country", "PlaceKey" });

            migrationBuilder.CreateIndex(
                name: "IX_PlaceNotes_ItemId_PlaceKey",
                table: "PlaceNotes",
                columns: new[] { "ItemId", "PlaceKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CollectionQuestions");

            migrationBuilder.DropTable(
                name: "PlaceNotes");

            migrationBuilder.DropColumn(
                name: "ReadState",
                table: "ContentItems");

            migrationBuilder.DropColumn(
                name: "AiCostUsd",
                table: "CollectionRuns");

            migrationBuilder.DropColumn(
                name: "NotesAdded",
                table: "CollectionRuns");
        }
    }
}
