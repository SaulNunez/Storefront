using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Storefront.Migrations
{
    /// <inheritdoc />
    public partial class AddVariantUploadFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Releases_ApplicationId",
                table: "Releases");

            migrationBuilder.AddColumn<string>(
                name: "FileName",
                table: "Variants",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Sha256",
                table: "Variants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UploadedAt",
                table: "Variants",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.CreateIndex(
                name: "IX_Releases_ApplicationId_Platform_VersionId",
                table: "Releases",
                columns: new[] { "ApplicationId", "Platform", "VersionId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Releases_ApplicationId_Platform_VersionId",
                table: "Releases");

            migrationBuilder.DropColumn(
                name: "FileName",
                table: "Variants");

            migrationBuilder.DropColumn(
                name: "Sha256",
                table: "Variants");

            migrationBuilder.DropColumn(
                name: "UploadedAt",
                table: "Variants");

            migrationBuilder.CreateIndex(
                name: "IX_Releases_ApplicationId",
                table: "Releases",
                column: "ApplicationId");
        }
    }
}
