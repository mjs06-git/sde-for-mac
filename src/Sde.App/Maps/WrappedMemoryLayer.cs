using Mapsui;
using Mapsui.Layers;
using Mapsui.Nts;
using NetTopologySuite.Geometries.Utilities;

namespace Sde.App.Maps;

/// <summary>Draws the visible copies of a vector layer on the Classic map and in print.</summary>
internal sealed class WrappedMemoryLayer(string name) : MemoryLayer(name)
{
	public override IEnumerable<IFeature> GetFeatures(MRect box, double resolution)
	{
		if (box == null || Extent is not MRect bounds)
		{
			return base.GetFeatures(box, resolution);
		}
		double margin = 64 * resolution;
		(int first, int last) = WebMercator.Worlds(box.MinX - margin, box.MaxX + margin, bounds.MinX, bounds.MaxX);
		return first == 0 && last == 0 ? base.GetFeatures(box, resolution) : Copies(box, resolution, first, last);
	}

	private IEnumerable<IFeature> Copies(MRect box, double resolution, int first, int last)
	{
		for (int world = first; world <= last; world++)
		{
			double shift = world * WebMercator.WorldWidth;
			MRect query = new MRect(box.MinX - shift, box.MinY, box.MaxX - shift, box.MaxY);
			foreach (IFeature feature in base.GetFeatures(query, resolution))
			{
				if (world == 0)
				{
					yield return feature;
					continue;
				}
				IFeature copy = (IFeature)feature.Clone();
				if (copy is GeometryFeature shape)
				{
					shape.Geometry.Apply(AffineTransformation.TranslationInstance(shift, 0));
				}
				else
				{
					copy.CoordinateVisitor((x, y, set) => set(x + shift, y));
				}
				// Clones retain their source id. Mapsui caches paths by id and modification time.
				copy.Modified();
				yield return copy;
			}
		}
	}
}
