using Sde.Core.Assessments;

namespace Sde.Reports;

/// <summary>The four SDE reports (each original came as an RDLC layout with and without photos).</summary>
public enum ReportKind
{
	/// <summary>One page per assessment (rptResidentialSummaryReport / rptNonResidentialSummary), variant chosen per structure type.</summary>
	Summary,
	/// <summary>Everything about one assessment (rptResidentialDetailReport / rptNonResidentialDetailReport), one section per assessment.</summary>
	Detail,
	/// <summary>Structure and Percent Damage list grouped by NFIP community (rptPercentDamaged).</summary>
	PercentDamaged,
	/// <summary>Community report: landscape, grouped by NFIP community → structure → assessment (rptCommunityRes).</summary>
	Community,
}

/// <summary>What to print. Assessments are printed in the order given (lists group them by community and structure in order of first appearance).</summary>
public sealed class ReportRequest
{
	public ReportKind Kind { get; init; }

	public IReadOnlyList<AssessmentFile> Assessments { get; init; }

	/// <summary>The original's "with photos" / "NoPhotos" layout choice.</summary>
	public bool IncludePhotos { get; init; } = true;

	/// <summary>Detail report only: add a "Why This Number" page after each assessment (not in FEMA's original).</summary>
	public bool IncludeExplanation { get; init; }

	/// <summary>Folder holding the photo files (SdeStore.AttachmentsFolder); photo path = Path.Combine(PhotosFolder, attachment.FileName).</summary>
	public string PhotosFolder { get; init; }

	/// <summary>Date printed in the footer; default DateTime.Now (the original's code.GetTheDate()).</summary>
	public DateTime? GeneratedOn { get; init; }

	/// <summary>Markup JSON by photo file name (see <c>SdeStore.GetPhotoMarkups</c>), drawn on the printed photos. Null: none.</summary>
	public IReadOnlyDictionary<string, string> PhotoMarkups { get; init; }

	/// <summary>The database's substantial-damage threshold (<c>SdeStore.GetMethods()</c>); the NFIP's 50 by default.</summary>
	public decimal SubstantialPercent { get; init; } = Determinations.DefaultSubstantialPercent;

	/// <summary>Leave out the owner's name, mailing address and phone numbers. The structure's own address stays.</summary>
	public bool LeaveOutOwnerDetails { get; init; }

	/// <summary>Detail report only: which sections print, in what order, and photos per page. Null: FEMA's layout (see <see cref="DetailLayout"/>).</summary>
	public DetailLayout DetailLayout { get; init; }

	/// <summary>The limits the Detail report's Methods appendix prints (<c>SdeStore.GetMethods()</c>). Null: the defaults.</summary>
	public Sde.Core.MethodsSettings Methods { get; init; }

	/// <summary>Prepared photos shared by several reports made in one go, so each photo is prepared once. Null: this report's own.</summary>
	internal Internal.PhotoLibrary Photos { get; init; }
}
