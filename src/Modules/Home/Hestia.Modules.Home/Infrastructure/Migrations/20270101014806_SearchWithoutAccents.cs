using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Hestia.Modules.Home.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SearchWithoutAccents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<NpgsqlTsVector>(
                name: "SearchVector",
                schema: "home",
                table: "Items",
                type: "tsvector",
                nullable: true,
                computedColumnSql: "setweight(to_tsvector('english'::regconfig, translate(normalize(\"Name\"), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'A') || setweight(to_tsvector('simple'::regconfig, translate(normalize(\"Name\" || ' ' || coalesce(\"Brand\", '') || ' ' || coalesce(\"Model\", '') || ' ' || coalesce(\"SerialNumber\", '') || ' ' || \"Tags\"), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'A') || setweight(to_tsvector('english'::regconfig, translate(normalize(coalesce(\"Category\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'B') || setweight(to_tsvector('simple'::regconfig, translate(normalize(coalesce(\"Category\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'B') || setweight(to_tsvector('english'::regconfig, translate(normalize(coalesce(\"Notes\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'C') || setweight(to_tsvector('simple'::regconfig, translate(normalize(coalesce(\"Notes\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'C')",
                stored: true,
                oldClrType: typeof(NpgsqlTsVector),
                oldType: "tsvector",
                oldNullable: true,
                oldComputedColumnSql: "setweight(to_tsvector('english'::regconfig, \"Name\"), 'A') || setweight(to_tsvector('simple'::regconfig, \"Name\" || ' ' || coalesce(\"Brand\", '') || ' ' || coalesce(\"Model\", '') || ' ' || coalesce(\"SerialNumber\", '') || ' ' || \"Tags\"), 'A') || setweight(to_tsvector('english'::regconfig, coalesce(\"Category\", '')), 'B') || setweight(to_tsvector('simple'::regconfig, coalesce(\"Category\", '')), 'B') || setweight(to_tsvector('english'::regconfig, coalesce(\"Notes\", '')), 'C') || setweight(to_tsvector('simple'::regconfig, coalesce(\"Notes\", '')), 'C')",
                oldStored: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<NpgsqlTsVector>(
                name: "SearchVector",
                schema: "home",
                table: "Items",
                type: "tsvector",
                nullable: true,
                computedColumnSql: "setweight(to_tsvector('english'::regconfig, \"Name\"), 'A') || setweight(to_tsvector('simple'::regconfig, \"Name\" || ' ' || coalesce(\"Brand\", '') || ' ' || coalesce(\"Model\", '') || ' ' || coalesce(\"SerialNumber\", '') || ' ' || \"Tags\"), 'A') || setweight(to_tsvector('english'::regconfig, coalesce(\"Category\", '')), 'B') || setweight(to_tsvector('simple'::regconfig, coalesce(\"Category\", '')), 'B') || setweight(to_tsvector('english'::regconfig, coalesce(\"Notes\", '')), 'C') || setweight(to_tsvector('simple'::regconfig, coalesce(\"Notes\", '')), 'C')",
                stored: true,
                oldClrType: typeof(NpgsqlTsVector),
                oldType: "tsvector",
                oldNullable: true,
                oldComputedColumnSql: "setweight(to_tsvector('english'::regconfig, translate(normalize(\"Name\"), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'A') || setweight(to_tsvector('simple'::regconfig, translate(normalize(\"Name\" || ' ' || coalesce(\"Brand\", '') || ' ' || coalesce(\"Model\", '') || ' ' || coalesce(\"SerialNumber\", '') || ' ' || \"Tags\"), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'A') || setweight(to_tsvector('english'::regconfig, translate(normalize(coalesce(\"Category\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'B') || setweight(to_tsvector('simple'::regconfig, translate(normalize(coalesce(\"Category\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'B') || setweight(to_tsvector('english'::regconfig, translate(normalize(coalesce(\"Notes\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'C') || setweight(to_tsvector('simple'::regconfig, translate(normalize(coalesce(\"Notes\", '')), 'ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž', 'AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz')), 'C')",
                oldStored: true);
        }
    }
}
