using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Hestia.Modules.Documents.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SearchWithoutAccents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<NpgsqlTsVector>(
                name: "SearchVector",
                schema: "documents",
                table: "Documents",
                type: "tsvector",
                nullable: true,
                computedColumnSql: "setweight(to_tsvector('english'::regconfig, translate(normalize(\"Title\"), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'A') || setweight(to_tsvector('simple'::regconfig, translate(normalize(\"Title\" || ' ' || \"Tags\"), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'A') || setweight(to_tsvector('english'::regconfig, translate(normalize(coalesce(\"Notes\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'B') || setweight(to_tsvector('simple'::regconfig, translate(normalize(coalesce(\"Notes\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'B') || setweight(to_tsvector('english'::regconfig, translate(normalize(coalesce(\"OcrText\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'C') || setweight(to_tsvector('simple'::regconfig, translate(normalize(coalesce(\"OcrText\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'C')",
                stored: true,
                oldClrType: typeof(NpgsqlTsVector),
                oldType: "tsvector",
                oldNullable: true,
                oldComputedColumnSql: "setweight(to_tsvector('english'::regconfig, \"Title\"), 'A') || setweight(to_tsvector('simple'::regconfig, \"Title\" || ' ' || \"Tags\"), 'A') || setweight(to_tsvector('english'::regconfig, coalesce(\"Notes\", '')), 'B') || setweight(to_tsvector('simple'::regconfig, coalesce(\"Notes\", '')), 'B') || setweight(to_tsvector('english'::regconfig, coalesce(\"OcrText\", '')), 'C') || setweight(to_tsvector('simple'::regconfig, coalesce(\"OcrText\", '')), 'C')",
                oldStored: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<NpgsqlTsVector>(
                name: "SearchVector",
                schema: "documents",
                table: "Documents",
                type: "tsvector",
                nullable: true,
                computedColumnSql: "setweight(to_tsvector('english'::regconfig, \"Title\"), 'A') || setweight(to_tsvector('simple'::regconfig, \"Title\" || ' ' || \"Tags\"), 'A') || setweight(to_tsvector('english'::regconfig, coalesce(\"Notes\", '')), 'B') || setweight(to_tsvector('simple'::regconfig, coalesce(\"Notes\", '')), 'B') || setweight(to_tsvector('english'::regconfig, coalesce(\"OcrText\", '')), 'C') || setweight(to_tsvector('simple'::regconfig, coalesce(\"OcrText\", '')), 'C')",
                stored: true,
                oldClrType: typeof(NpgsqlTsVector),
                oldType: "tsvector",
                oldNullable: true,
                oldComputedColumnSql: "setweight(to_tsvector('english'::regconfig, translate(normalize(\"Title\"), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'A') || setweight(to_tsvector('simple'::regconfig, translate(normalize(\"Title\" || ' ' || \"Tags\"), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'A') || setweight(to_tsvector('english'::regconfig, translate(normalize(coalesce(\"Notes\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'B') || setweight(to_tsvector('simple'::regconfig, translate(normalize(coalesce(\"Notes\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'B') || setweight(to_tsvector('english'::regconfig, translate(normalize(coalesce(\"OcrText\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'C') || setweight(to_tsvector('simple'::regconfig, translate(normalize(coalesce(\"OcrText\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'C')",
                oldStored: true);
        }
    }
}
