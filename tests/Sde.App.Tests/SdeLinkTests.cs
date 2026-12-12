using Sde.App.Services;

namespace Sde.App.Tests;

public class SdeLinkTests
{
	private static readonly Guid Structure = Guid.Parse("11111111-2222-3333-4444-555555555555");
	private static readonly Guid Database = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

	[Fact]
	public void A_formatted_link_reads_back()
	{
		string link = SdeLink.Format(Structure, Database);
		Assert.Equal("sde://structure/11111111-2222-3333-4444-555555555555?db=aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", link);
		Assert.True(SdeLink.TryParse(link, out Guid structure, out Guid? database, out _));
		Assert.Equal(Structure, structure);
		Assert.Equal(Database, database);
	}

	[Fact]
	public void The_database_is_optional()
	{
		Assert.Equal("sde://structure/" + Structure, SdeLink.Format(Structure, Guid.Empty));
		Assert.True(SdeLink.TryParse("sde://structure/" + Structure, out Guid structure, out Guid? database, out _));
		Assert.Equal(Structure, structure);
		Assert.Null(database);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("https://structure/11111111-2222-3333-4444-555555555555")]
	[InlineData("not a link")]
	public void Another_scheme_is_refused(string text) => Assert.False(SdeLink.TryParse(text, out _, out _, out string problem) || problem == null);

	[Theory]
	[InlineData("sde://structure/not-a-guid")]
	[InlineData("sde://structure/00000000-0000-0000-0000-000000000000")]
	[InlineData("sde://structure/")]
	[InlineData("sde://structure")]
	[InlineData("sde://other/11111111-2222-3333-4444-555555555555")]
	[InlineData("sde://structure/11111111-2222-3333-4444-555555555555/extra")]
	[InlineData("sde://structure/11111111-2222-3333-4444-555555555555?db=nope")]
	[InlineData("sde://structure/11111111-2222-3333-4444-555555555555?db=")]
	public void A_link_missing_or_with_bad_parts_is_refused(string text)
	{
		Assert.False(SdeLink.TryParse(text, out Guid structure, out _, out string problem));
		Assert.Equal(Guid.Empty, structure);
		Assert.False(string.IsNullOrEmpty(problem));
	}
}
