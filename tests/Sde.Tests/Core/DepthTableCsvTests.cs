using Sde.Core;
using Sde.Core.Assessments;

namespace Sde.Tests.Core;

/// <summary>A depth table as CSV: the layout, the round trip, and the rows it refuses.</summary>
public class DepthTableCsvTests : IDisposable
{
	private readonly TempDatabase _db = new TempDatabase();

	public void Dispose() => _db.Dispose();

	private ReferenceData Reference => _db.Store.Reference;

	private static DepthDamageTable Table() => new DepthDamageTable
	{
		Name = "Synthetic",
		BuildingType = DepthTableBuildingType.Residential,
		Rows =
		{
			new DepthDamageRow { DepthFt = 2.5m, Percents = { ["Floor Finish"] = 60.25m, ["Plumbing"] = 30m } },
			new DepthDamageRow { DepthFt = -1m, Percents = { ["Floor Finish"] = 0m, ["Plumbing"] = null } },
		},
	};

	[Fact]
	public void TheFileHasADepthColumnThenOneColumnPerElement_RowsByDepth_AndBlanksForNoValue()
	{
		string csv = DepthTableCsv.Write(Table(), Reference);
		string[] lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

		Assert.StartsWith("Depth (ft),", lines[0]);
		Assert.Contains("Floor Finish", lines[0]);
		Assert.Equal(DepthDamageTable.ElementNames(DepthTableBuildingType.Residential, Reference).Count + 1, lines[0].Split(',').Length);
		Assert.Equal(3, lines.Length);
		Assert.StartsWith("-1,", lines[1]);
		Assert.Contains(",0,", lines[1]);
		Assert.StartsWith("2.5,", lines[2]);
		Assert.Contains("60.25", lines[2]);
	}

	[Fact]
	public void WhatIsWritten_ReadsBackTheSame()
	{
		DepthTableChecksResult(DepthTableCsv.Write(Table(), Reference), out List<DepthDamageRow> rows);

		Assert.Equal(new[] { -1m, 2.5m }, rows.Select(r => r.DepthFt).ToArray());
		Assert.Equal(0m, rows[0].Percents["Floor Finish"]);
		Assert.False(rows[0].Percents.ContainsKey("Plumbing"));
		Assert.Equal(60.25m, rows[1].Percents["Floor Finish"]);
		Assert.Equal(30m, rows[1].Percents["Plumbing"]);
	}

	private void DepthTableChecksResult(string csv, out List<DepthDamageRow> rows)
	{
		DepthCsvResult result = DepthTableCsv.Read(csv, DepthTableBuildingType.Residential, Reference);
		Assert.Empty(result.Problems);
		rows = result.Rows;
	}

	[Fact]
	public void ColumnsMatchIgnoringCase_AndUnitsAndBlankRowsAreAccepted()
	{
		DepthCsvResult result = DepthTableCsv.Read("﻿depth,floor finish,PLUMBING\n0 ft,10%,\n\n3,50,20 %\n", DepthTableBuildingType.Residential, Reference);

		Assert.Empty(result.Problems);
		Assert.Equal(2, result.Rows.Count);
		Assert.Equal(10m, result.Rows[0].Percents["Floor Finish"]);
		Assert.Equal(20m, result.Rows[1].Percents["Plumbing"]);
	}

	[Theory]
	[InlineData("", "The file is empty.")]
	[InlineData("Feet,Plumbing\n1,5\n", "first column must be the depth")]
	[InlineData("Depth (ft),Roof Rocket\n1,5\n", "\"Roof Rocket\" isn't a building element")]
	[InlineData("Depth (ft),Plumbing,Plumbing\n1,5,6\n", "in the file twice")]
	[InlineData("Depth (ft)\n1\n", "no element columns")]
	[InlineData("Depth (ft),Plumbing\n", "no rows of depths")]
	[InlineData("Depth (ft),Plumbing\n1,5\nabc,6\n", "Row 3: \"abc\" isn't a depth")]
	[InlineData("Depth (ft),Plumbing\n1,five\n", "Row 2: \"five\" isn't a percent for Plumbing")]
	[InlineData("Depth (ft),Plumbing\n1,5\n2,101\n", "Row 3: Plumbing must be from 0 to 100")]
	[InlineData("Depth (ft),Plumbing\n1,-1\n", "Row 2: Plumbing must be from 0 to 100")]
	[InlineData("Depth (ft),Plumbing\n1,5\n1,6\n", "Row 3: depths must increase")]
	[InlineData("Depth (ft),Plumbing\n3,5\n1,6\n", "Row 3: depths must increase")]
	[InlineData("Depth (ft),Plumbing\n500,5\n", "Row 2: the depth must be from")]
	[InlineData("Depth (ft),Plumbing\n1,\"4,5\"\n", "isn't a percent")]
	public void BadFiles_AreRefusedWithTheRowAndReason(string csv, string expected)
	{
		DepthCsvResult result = DepthTableCsv.Read(csv, DepthTableBuildingType.Residential, Reference);

		Assert.Contains(result.Problems, p => p.Contains(expected, StringComparison.Ordinal));
		Assert.Empty(result.Rows);
	}

	[Fact]
	public void AColumnOfTheOtherBuildingType_IsRefused_AndRowNumbersCountBlankLines()
	{
		string nonResidentialOnly = DepthDamageTable.ElementNames(DepthTableBuildingType.NonResidential, Reference)
			.Except(DepthDamageTable.ElementNames(DepthTableBuildingType.Residential, Reference)).FirstOrDefault();
		if (nonResidentialOnly != null)
		{
			Assert.NotEmpty(DepthTableCsv.Read($"Depth (ft),\"{nonResidentialOnly}\"\n1,5\n", DepthTableBuildingType.Residential, Reference).Problems);
		}

		DepthCsvResult result = DepthTableCsv.Read("Depth (ft),Plumbing\n\n1,5\n\n1,6\n", DepthTableBuildingType.Residential, Reference);
		Assert.Contains("Row 5: depths must increase", result.Problems[0]);
	}
}
