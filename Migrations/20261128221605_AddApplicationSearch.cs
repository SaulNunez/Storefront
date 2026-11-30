using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Storefront.Migrations
{
    /// <inheritdoc />
    public partial class AddApplicationSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "SearchVector",
                table: "Applications",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "setweight(to_tsvector('english', coalesce(\"Name\", '')), 'A') ||\nsetweight(to_tsvector('english', coalesce(\"ElevatorPitch\", '')), 'B') ||\nsetweight(to_tsvector('english', coalesce(\"Description\", '')), 'C')",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_Applications_DownloadCount",
                table: "Applications",
                column: "DownloadCount");

            migrationBuilder.CreateIndex(
                name: "IX_Applications_SearchVector",
                table: "Applications",
                column: "SearchVector")
                .Annotation("Npgsql:IndexMethod", "GIN");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Applications_DownloadCount",
                table: "Applications");

            migrationBuilder.DropIndex(
                name: "IX_Applications_SearchVector",
                table: "Applications");

            migrationBuilder.DropColumn(
                name: "SearchVector",
                table: "Applications");
        }
    }
}
