using Sde.App.Services;
using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.App.Tests;

public class UndoServiceTests
{
	private static AssessmentFile File() => new AssessmentFile
	{
		Property = new PropertyRecord { PropertyID = Guid.NewGuid(), SquareFootage = 1450.00m },
		Assessment = new AssessmentRecord { AssessmentID = Guid.NewGuid(), PercentDamage = 49.999999999999999999m },
	};

	[Fact]
	public void BothKindsOfSnapshot_ReadBack_WithEveryDigit()
	{
		AssessmentFile file = File();
		ShapeRecord shape = new ShapeRecord { ShapeID = 7, ShapeType = "c", TotalSqFt = 1450.00m };

		UndoStep plain = UndoService.ReadStep(UndoService.Snapshot(file));
		Assert.Null(plain.Shapes);
		Assert.Equal(49.999999999999999999m, plain.Assessment.Assessment.PercentDamage);

		UndoStep withShapes = UndoService.ReadStep(UndoService.Snapshot(file, new[] { shape }));
		Assert.Equal(49.999999999999999999m, withShapes.Assessment.Assessment.PercentDamage);
		Assert.Equal(1450.00m, Assert.Single(withShapes.Shapes).TotalSqFt);
		Assert.Equal(file.Assessment.AssessmentID, UndoService.Read(UndoService.Snapshot(file, new[] { shape })).Assessment.AssessmentID);
	}

	[Fact]
	public void SameShapes_ComparesValues_NotDecimalPlacesOrIds()
	{
		ShapeRecord a = new ShapeRecord { ShapeID = 7, ShapeType = "c", TotalSqFt = 1450.00m };
		ShapeRecord b = new ShapeRecord { ShapeID = null, ShapeType = "c", TotalSqFt = 1450m };
		Assert.True(UndoService.SameShapes(new[] { a }, new[] { b }));
		Assert.False(UndoService.SameShapes(new[] { a }, new[] { new ShapeRecord { ShapeType = "c", TotalSqFt = 900m } }));
		Assert.False(UndoService.SameShapes(new[] { a }, Array.Empty<ShapeRecord>()));
	}
}
