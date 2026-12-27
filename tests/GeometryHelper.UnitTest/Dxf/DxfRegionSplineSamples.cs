using GeometryHelper.Dxf;
using GeometryHelper.Geometry;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Splines and ACIS data AutoCAD 2021 wrote for our own feed: a closed spline fitted through (0, 0), (20, 5), (25, 20),
    /// (10, 30) and (-5, 15), and an open one through (0, 0), (10, 8), (20, 8) and (30, 0).
    /// </summary>
    internal static class DxfRegionSplineSamples
    {
        internal static DxfSpline ClosedSpline(double dx) =>
            new DxfSpline(
                3,
                false,
                true,
                true,
                new[]
                {
                    P(dx, 0, 0),
                    P(dx, 6.52536908812000771, -2.154479168158765834),
                    P(dx, 20.88504123718777095, 1.227235168235302432),
                    P(dx, 29.38149797330455471, 21.80970323773623676),
                    P(dx, 7.898524627969399248, 35.37522834778133074),
                    P(dx, -7.878417190596454844, 18.42859136637844841),
                    P(dx, -5.004729629894938192, 1.652410091178780016),
                    P(dx, 0, 0),
                },
                new[]
                {
                    0,
                    0,
                    0,
                    0,
                    20.61552812808830382,
                    36.42691642893019832,
                    54.45467280625014439,
                    75.66787624184657091,
                    91.47926454268846896,
                    91.47926454268846896,
                    91.47926454268846896,
                    91.47926454268846896,
                },
                null,
                1e-10,
                1e-9
            );

        internal static DxfSpline OpenSpline(double dx) =>
            new DxfSpline(
                3,
                false,
                false,
                false,
                new[]
                {
                    P(dx, 0, 0),
                    P(dx, 2.9969578253941904, 3.280737204873999335),
                    P(dx, 8.3341465398548848, 9.123299765013413776),
                    P(dx, 21.6658534601450867, 9.123299765013410223),
                    P(dx, 27.0030421746058096, 3.280737204873997559),
                    P(dx, 30, 0),
                },
                new[]
                {
                    0,
                    0,
                    0,
                    0,
                    12.80624847486569706,
                    22.80624847486569706,
                    35.61249694973139412,
                    35.61249694973139412,
                    35.61249694973139412,
                    35.61249694973139412,
                },
                null,
                1e-10,
                1e-9
            );

        private static GeoPoint3 P(double dx, double x, double y) => new GeoPoint3(dx + x, y, 0);

        /// <summary>The SAB of R2018 of the closed spline's region, from the data store of the DXF AutoCAD saved.</summary>
        internal const string ClosedSab =
            "QVNNIEJpbmFyeUZpbGU0HFcAAAAAAAACAAAABAAAAAcQQXV0b2Rlc2sgQXV0b0NBRAcUQVNNIDIyNi4wLjAuNjU1MzUgTlQH"
            + "GFN1biBEZWMgMjcgMTc6NTQ6MTIgMjAyNgZmZmZmZmY5QAaN7bWg98awPga7vdfZ33zbPQ0JYXNtaGVhZGVyDP////8E////"
            + "/wcNMjI2LjAuMC42NTUzNRENBGJvZHkM/////wT/////DP////8MAgAAAAz/////DP////8RDQRsdW1wDP////8E/////wz/"
            + "////DP////8MAwAAAAwBAAAAEQ0Fc2hlbGwM/////wT/////DP////8M/////wz/////DAQAAAAM/////wwCAAAAEQ0EZmFj"
            + "ZQz/////BP////8M/////wz/////DAUAAAAMAwAAAAz/////DAYAAAALCgsRDQRsb29wDP////8E/////wz/////DP////8M"
            + "BwAAAAwEAAAAEQ4FcGxhbmUNB3N1cmZhY2UM/////wT/////DP////8TxhpTUaCVIUBPJ6V2PfEpQAAAAAAAAAAAFAAAAAAA"
            + "AAAAAAAAAAAAAAAAAAAAAADwPxQAAAAAAADwPwAAAAAAAAAAAAAAAAAAAAALCwsLCxENBmNvZWRnZQz/////BP////8M////"
            + "/wwHAAAADAcAAAAM/////wwIAAAACwwFAAAABAAAAAAM/////xENBGVkZ2UM/////wT/////DP////8MCQAAAAYAAAAAAAAA"
            + "AAwJAAAABq4+MEWs3lZADAcAAAAMCgAAAAsHB3Vua25vd24RDQZ2ZXJ0ZXgM/////wT/////DP////8MCAAAAAQCAAAADAsA"
            + "AAARDghpbnRjdXJ2ZQ0FY3VydmUM/////wT/////DP////8LDw0NZXhhY3RfaW50X2N1cgRIWAAAFQAAAAANBG51YnMEAwAA"
            + "ABUCAAAABAYAAAAGAAAAAAAAAAAEAwAAAAZJ6FtAk500QAQBAAAABq4wkjKlNkJABAEAAAAGypzwtzI6S0AEAQAAAAZpIP57"
            + "vupSQAQBAAAABq4+MEWs3lZABAMAAAAGAAAAAAAAAAAGAAAAAAAAAAAGAAAAAAAAAAAGFzivWvoZGkAG0T35kl88AcAGAAAA"
            + "AAAAAAAGNlUBEJLiNEAGnCUBWMGi8z8GAAAAAAAAAAAGVtXm2alhPUAG3oodtkjPNUAGAAAAAAAAAAAG1h0P1xaYH0AGYCCF"
            + "ewewQUAGAAAAAAAAAAAGhGzHy3+DH8AGgvHtKbhtMkAGAAAAAAAAAAAGP+IW2NcEFMAGgRdTkEVw+j8GAAAAAAAAAAAGAAAA"
            + "AAAAAAAGAAAAAAAAAAAGAAAAAAAAAAAGAAAAAAAAAAANDG51bGxfc3VyZmFjZQ0MbnVsbF9zdXJmYWNlDQZudWxsYnMNBm51"
            + "bGxicwsLBAAAAAAEAQAAAAYAAAAAAAAAAAQEAAAABknoW0CTnTRABq4wkjKlNkJABsqc8LcyOktABmkg/nu+6lJABAAAAAAK"
            + "BgAAAAAAAPA/CgYAAAAAAAAAABUAAAAAFQAAAAAQCwsRDQVwb2ludAz/////BP////8M/////xMAAAAAAAAAAAAAAAAAAAAA"
            + "AAAAAAAAAAARDgNFbmQOAm9mDgNBU00NBGRhdGE=";

        /// <summary>The SAT of R2000 of the open spline and the line from (130, 0) to (100, 0).</summary>
        internal static readonly string[] OpenSat =
        {
            "400 16 1 0          ",
            "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
            "25.39999999999999858 9.999999999999999547e-07 1.000000000000000036e-10 ",
            "body $-1 $1 $-1 $-1 #",
            "lump $-1 $-1 $2 $0 #",
            "shell $-1 $-1 $-1 $3 $-1 $1 #",
            "face $-1 $-1 $4 $2 $-1 $5 reversed double out #",
            "loop $-1 $-1 $6 $3 #",
            "plane-surface $-1 115 2.762713785004471401 0 -0 -0 -1 -1 0 0 forward_v I I I I #",
            "coedge $-1 $7 $7 $-1 $8 reversed $4 $-1 #",
            "coedge $-1 $6 $6 $-1 $9 reversed $4 $-1 #",
            "edge $-1 $10 $11 $6 $12 forward #",
            "edge $-1 $11 $10 $7 $13 forward #",
            "vertex $-1 $8 $14 #",
            "vertex $-1 $8 $15 #",
            "straight-curve $-1 130 0 0 -1 0 0 F 0 F 30 #",
            "intcurve-curve $-1 forward { exactcur nubs 3 open 4 ",
            " 0 3 12.80624847486569706 1 22.80624847486569706 1 35.61249694973139412 3 ",
            " 100 0 0 ",
            " 102.9969578253941904 3.280737204873999335 0 ",
            " 108.3341465398548848 9.123299765013413776 0 ",
            " 121.6658534601450867 9.123299765013410223 0 ",
            " 127.0030421746058096 3.280737204873997559 0 ",
            " 130 0 0 ",
            " 0 ",
            " ",
            " null_surface ",
            " null_surface ",
            " nullbs ",
            " nullbs ",
            " I I ",
            " 0 ",
            " 0 ",
            " 2 12.80624847486569706 22.80624847486569706 ",
            " F 1 F 0 } F 0 F 35.61249694973139412 #",
            "point $-1 130 0 0 #",
            "point $-1 100 0 0 #",
        };
    }
}
