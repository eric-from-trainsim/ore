// ORE - Other Route Editor
// File: ServiceAddresses.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 15:25 UTC  Created (user: service addresses can change, so they are settings on their own tab, with the keywords the imagery services have).
//                         The addresses of the internet services, Settings > Services. The imagery services stay in ImageryServices.ini and are shown on that tab too.
//   2026-12-29 14:26 UTC  topoIndexService: the list of the USGS historical topo sheets.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ORE.Imagery;

namespace ORE
{
    /// <summary>Addresses of the services ORE asks. An empty or unusable setting gives the built-in address.</summary>
    public static class ServiceAddresses
    {
        public const string Section = "Services";
        public const string OsmData = "osmDataService", OsmExport = "osmExportPage", Railways = "railwayMapService",
            Dep3 = "height3depService", Lidar = "lidarIndexService", Hrdem = "heightHrdemService", TerrainTiles = "heightTerrainTileService", Srtm = "heightSrtmService", Topo = "topoIndexService";

        /// <summary>Built-in address and the keywords it can't do without.</summary>
        static readonly Dictionary<string, (string Address, string[] Needs)> Known = new Dictionary<string, (string, string[])>(StringComparer.OrdinalIgnoreCase)
        {
            [OsmData] = ("https://overpass.private.coffee/api/interpreter", new string[0]),
            [OsmExport] = ("https://www.openstreetmap.org/export#map={zoom}/{lat}/{lon}", new string[0]),
            [Railways] = ("https://tiles.openrailwaymap.org/standard/{z}/{x}/{y}.png", new[] { "{z}", "{x}", "{y}" }),
            [Topo] = ("https://prd-tnm.s3.amazonaws.com/StagedProducts/Maps/Metadata/historicaltopo.zip", new string[0]),
            [Dep3] = ("https://elevation.nationalmap.gov/arcgis/rest/services/3DEPElevation/ImageServer/exportImage?bbox={xmin},{ymin},{xmax},{ymax}&bboxSR=3857&imageSR=3857&size={width},{height}&format=tiff&pixelType=F32&noData=-999999&noDataInterpretation=esriNoDataMatchAny&interpolation=RSP_BilinearInterpolation&f=image",
                new[] { "{xmin}", "{ymin}", "{xmax}", "{ymax}", "{width}", "{height}" }),
            [Lidar] = ("https://raw.githubusercontent.com/hobuinc/usgs-lidar/master/boundaries/resources.geojson", new string[0]),
            [Hrdem] = ("https://datacube.services.geo.ca/stac/api/search?collections=hrdem-mosaic-1m&bbox={minlon},{minlat},{maxlon},{maxlat}&limit=100&fields=id,bbox,assets.dtm.href,-geometry,-links",
                new[] { "{minlat}", "{minlon}", "{maxlat}", "{maxlon}" }),
            [TerrainTiles] = ("https://s3.amazonaws.com/elevation-tiles-prod/geotiff/{z}/{x}/{y}.tif", new[] { "{z}", "{x}", "{y}" }),
            [Srtm] = ("https://s3.amazonaws.com/elevation-tiles-prod/skadi/{band}/{cell}.hgt.gz", new[] { "{cell}" }),
        };

        public static string BuiltIn(string key) => Known[key].Address;

        /// <summary>The address in use.</summary>
        public static string Get(string key)
        {
            var text = EditorSettings.Current.GetString(key, "").Trim();
            return text.Length > 0 && Problem(key, text) == null ? text : BuiltIn(key);
        }

        /// <summary>Why an address can't be used, null when it can. Empty is fine: the built-in one.</summary>
        public static string Problem(string key, string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || !Known.TryGetValue(key, out var known)) return null;
            if (!IsWeb(text)) return "must be an address that starts with https:// or http://";
            var missing = known.Needs.Where(k => text.IndexOf(k, StringComparison.OrdinalIgnoreCase) < 0).ToList();
            return missing.Count == 0 ? null : "needs " + string.Join(" ", missing);
        }

        public static bool IsWeb(string text) => Uri.TryCreate((text ?? "").Trim(), UriKind.Absolute, out var address) && (address.Scheme == "https" || address.Scheme == "http");

        public static bool Has(string address, string keyword) => address.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>The address with its keywords filled in.</summary>
        public static string Fill(string address, params (string Keyword, string Value)[] values)
        {
            foreach (var (keyword, value) in values) address = ImageryService.Rep(address, keyword, value);
            return address;
        }

        public static string Number(double value, string format = "0.###") => value.ToString(format, CultureInfo.InvariantCulture);
    }
}
