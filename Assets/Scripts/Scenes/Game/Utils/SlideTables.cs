using MajdataPlay.Collections;
using MajdataPlay.Scenes.Game.Notes.Slide;
using MajdataPlay.IO;
using MajdataPlay.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using MajdataPlay.Scenes.Game.Parsing;
using MajdataPlay.Settings;
using MajdataPlay.Buffers;

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Slide.Utils
{
    public static class SlideTables
    {
        class StaticSlideTable
        {
            public string Name { get; init; } = string.Empty;
            /// <summary>
            /// The slide code of the shape starting at key 1, without shorthand; other start keys and mirrored shapes are
            /// matched by <see cref="TryMatchSlideCode"/>.
            /// </summary>
            public string SlideCode { get; init; } = string.Empty;
            public PredefinedSlideArea[] JudgeQueue { get; init; } = Array.Empty<PredefinedSlideArea>();
            public float Const { get; init; } = 0f;
            public float ClassicConst { get; init; } = 0f;
            public SlideTable Build()
            {
                var rentedArray = Pool<SlideArea>.Rent(JudgeQueue.Length, true);
                for (var i = 0; i < JudgeQueue.Length; i++)
                {
                    rentedArray[i] = JudgeQueue[i].Build();
                }
                return new SlideTable(rentedArray, JudgeQueue.Length)
                {
                    Name = Name,
                    Const = Const,
                    ClassicConst = ClassicConst
                };
            }
        }
        class StaticWifiTable
        {
            public string Name { get; init; } = string.Empty;
            public PredefinedSlideArea[] Left { get; init; } = Array.Empty<PredefinedSlideArea>();
            public PredefinedSlideArea[] Center { get; init; } = Array.Empty<PredefinedSlideArea>();
            public PredefinedSlideArea[] Right { get; init; } = Array.Empty<PredefinedSlideArea>();
            public float Const { get; init; } = 0f;
            public WifiTable Build()
            {
                var rentedArrayForLeft = Pool<SlideArea>.Rent(Left.Length, true);
                var rentedArrayForCenter = Pool<SlideArea>.Rent(Center.Length, true);
                var rentedArrayForRight = Pool<SlideArea>.Rent(Right.Length, true);
                for (var i = 0; i < Left.Length; i++)
                {
                    rentedArrayForLeft[i] = Left[i].Build();
                }
                for (var i = 0; i < Center.Length; i++)
                {
                    rentedArrayForCenter[i] = Center[i].Build();
                }
                for (var i = 0; i < Right.Length; i++)
                {
                    rentedArrayForRight[i] = Right[i].Build();
                }
                return new WifiTable(rentedArrayForLeft,
                                     rentedArrayForCenter,
                                     rentedArrayForRight,
                                     Left.Length,
                                     Center.Length,
                                     Right.Length)
                {
                    Name = Name,
                    Const = Const
                };
            }
        }
        readonly struct PredefinedSlideArea
        {
            public ReadOnlySpan<SensorArea> Areas
            {
                get => _areas;
            }
            public int ArrowProgressWhenOn { get; init; }
            public int ArrowProgressWhenFinished { get; init; }
            public bool IsSkippable { get; init; }
            public bool IsLast { get; init; }

            readonly SensorArea[] _areas;
            public PredefinedSlideArea(ReadOnlySpan<SensorArea> areas)
            {
                _areas = areas.ToArray();
            }
            public SlideArea Build()
            {
                Span<(SensorArea, bool)> areaInfos = stackalloc (SensorArea, bool)[_areas.Length];
                for (var i = 0; i < _areas.Length; i++)
                {
                    areaInfos[i] = (_areas[i], IsLast);
                }
                return new SlideArea(areaInfos, ArrowProgressWhenOn, ArrowProgressWhenFinished)
                {
                    IsSkippable = IsSkippable
                };
            }
        }
        readonly static StaticSlideTable[] SLIDE_TABLES = new StaticSlideTable[]
        {
            new StaticSlideTable()
            {
                Name = "circle2",
                SlideCode = "1Q9K2",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3,false),
                    BuildSlideArea(SensorArea.A2,5,7,true,true)
                },
                Const = 0.465f,
                ClassicConst = 0.5293f

            },
            new StaticSlideTable()
            {
                Name = "circle3",
                SlideCode = "1Q9K3",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.A2,7,11,false),
                    BuildSlideArea(SensorArea.A3,13,15,true,true)
                },
                Const = 0.233f,
                ClassicConst = 0.2726f
            },
            new StaticSlideTable()
            {
                Name = "circle4",
                SlideCode = "1Q9K4",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.A2,7,11),
                    BuildSlideArea(SensorArea.A3,14,19),
                    BuildSlideArea(SensorArea.A4,21,23,true,true)
                },
                Const = 0.155f,
                ClassicConst = 0.1836f
            },
            new StaticSlideTable()
            {
                Name = "circle5",
                SlideCode = "1Q9K5",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.A2,7,11),
                    BuildSlideArea(SensorArea.A3,14,19),
                    BuildSlideArea(SensorArea.A4,23,27),
                    BuildSlideArea(SensorArea.A5,29,31,true,true)
                },
                Const = 0.116f,
                ClassicConst = 0.1384f
            },
            new StaticSlideTable()
            {
                Name = "circle6",
                SlideCode = "1Q9K6",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.A2,7,11),
                    BuildSlideArea(SensorArea.A3,14,19),
                    BuildSlideArea(SensorArea.A4,23,27),
                    BuildSlideArea(SensorArea.A5,31,35),
                    BuildSlideArea(SensorArea.A6,37,39,true,true)
                },
                Const = 0.093f,
                ClassicConst = 0.1111f
            },
            new StaticSlideTable()
            {
                Name = "circle7",
                SlideCode = "1Q9K7",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.A2,7,11),
                    BuildSlideArea(SensorArea.A3,14,19),
                    BuildSlideArea(SensorArea.A4,23,27),
                    BuildSlideArea(SensorArea.A5,31,35),
                    BuildSlideArea(SensorArea.A6,39,43),
                    BuildSlideArea(SensorArea.A7,45,47,true,true)
                },
                Const = 0.078f,
                ClassicConst = 0.0927f
            },
            new StaticSlideTable()
            {
                Name = "circle8",
                SlideCode = "1Q9K8",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.A2,7,11),
                    BuildSlideArea(SensorArea.A3,14,19),
                    BuildSlideArea(SensorArea.A4,23,27),
                    BuildSlideArea(SensorArea.A5,31,35),
                    BuildSlideArea(SensorArea.A6,39,43),
                    BuildSlideArea(SensorArea.A7,46,51),
                    BuildSlideArea(SensorArea.A8,53,55,true,true)
                },
                Const = 0.066f,
                ClassicConst = 0.0796f
            },
            new StaticSlideTable()
            {
                Name = "circle1",
                SlideCode = "1Q9K1",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.A2,7,11),
                    BuildSlideArea(SensorArea.A3,14,19),
                    BuildSlideArea(SensorArea.A4,23,27),
                    BuildSlideArea(SensorArea.A5,31,35),
                    BuildSlideArea(SensorArea.A6,39,43),
                    BuildSlideArea(SensorArea.A7,46,51),
                    BuildSlideArea(SensorArea.A8,54,59),
                    BuildSlideArea(SensorArea.A1,61,63,true,true)
                },
                Const = 0.058f,
                ClassicConst = 0.0697f
            },
            new StaticSlideTable()
            {
                Name = "line3",
                SlideCode = "1K3",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(new SensorArea[]{SensorArea.A2,SensorArea.B2 },6,9,false),
                    BuildSlideArea(SensorArea.A3,10,13,true,true)
                },
                Const = 0.182f,
                ClassicConst = 0.2106f
            },
            new StaticSlideTable()
            {
                Name = "line4",
                SlideCode = "1K4",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B2,6,9),
                    BuildSlideArea(SensorArea.B3,11,14),
                    BuildSlideArea(SensorArea.A4,15,18,true,true)
                },
                Const = 0.19f,
                ClassicConst = 0.2106f
            },
            new StaticSlideTable()
            {
                Name = "line5",
                SlideCode = "1K5",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B1,5,7),
                    BuildSlideArea(SensorArea.C,10,12),
                    BuildSlideArea(SensorArea.B5,13,16),
                    BuildSlideArea(SensorArea.A5,17,19,true,true)
                },
                Const = 0.152f,
                ClassicConst = 0.191f
            },
            new StaticSlideTable()
            {
                Name = "line6",
                SlideCode = "1K6",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B8,6, 9),
                    BuildSlideArea(SensorArea.B7,11,14),
                    BuildSlideArea(SensorArea.A6,15,18,true,true)
                },
                Const = 0.19f,
                ClassicConst = 0.2106f
            },
            new StaticSlideTable()
            {
                Name = "line7",
                SlideCode = "1K7",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(new SensorArea[]{SensorArea.A8,SensorArea.B8 },6,9,false),
                    BuildSlideArea(SensorArea.A7,10,13,true,true)
                },
                Const = 0.182f,
                ClassicConst = 0.2106f
            },
            new StaticSlideTable()
            {
                Name = "v1",
                SlideCode = "1CK1",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,4,7),
                    BuildSlideArea(SensorArea.C,8,13),
                    BuildSlideArea(SensorArea.B1,14,16),
                    BuildSlideArea(SensorArea.A1,17,19,true,true)
                },
                Const = 0.185f,
                ClassicConst = 0.191f
            },
            new StaticSlideTable()
            {
                Name = "v2",
                SlideCode = "1CK2",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,4,7),
                    BuildSlideArea(SensorArea.C,8,13),
                    BuildSlideArea(SensorArea.B2,14,16),
                    BuildSlideArea(SensorArea.A2,17,19,true,true)
                },
                Const = 0.15f,
                ClassicConst = 0.191f
            },
            new StaticSlideTable()
            {
                Name = "v3",
                SlideCode = "1CK3",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,4,7),
                    BuildSlideArea(SensorArea.C,8,13),
                    BuildSlideArea(SensorArea.B3,14,16),
                    BuildSlideArea(SensorArea.A3,17,19,true,true)
                },
                Const = 0.158f,
                ClassicConst = 0.191f
            },
            new StaticSlideTable()
            {
                Name = "v4",
                SlideCode = "1CK4",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,4,7),
                    BuildSlideArea(SensorArea.C,8,13),
                    BuildSlideArea(SensorArea.B4, 14, 16),
                    BuildSlideArea(SensorArea.A4,17,19,true,true)
                },
                Const = 0.158f,
                ClassicConst = 0.191f
            },
            new StaticSlideTable()
            {
                Name = "v6",
                SlideCode = "1CK6",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,4,7),
                    BuildSlideArea(SensorArea.C,8,13),
                    BuildSlideArea(SensorArea.B6,14,16),
                    BuildSlideArea(SensorArea.A6,17,19,true,true)
                },
                Const = 0.158f,
                ClassicConst = 0.191f
            },
            new StaticSlideTable()
            {
                Name = "v7",
                SlideCode = "1CK7",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,4,7),
                    BuildSlideArea(SensorArea.C,8,13),
                    BuildSlideArea(SensorArea.B7,14,16),
                    BuildSlideArea(SensorArea.A7,17,19,true,true)
                },
                Const = 0.158f,
                ClassicConst = 0.191f
            },
            new StaticSlideTable()
            {
                Name = "v8",
                SlideCode = "1CK8",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,4,7),
                    BuildSlideArea(SensorArea.C,8,13),
                    BuildSlideArea(SensorArea.B8,14,16),
                    BuildSlideArea(SensorArea.A8,17,19,true,true)
                },
                Const = 0.154f,
                ClassicConst = 0.191f
            },
            new StaticSlideTable()
            {
                Name = "ppqq1",
                SlideCode = "1P3K1",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,5,7),
                    BuildSlideArea(SensorArea.C,10,13),
                    BuildSlideArea(SensorArea.B4,15,17),
                    BuildSlideArea(SensorArea.A3,21,26),
                    BuildSlideArea(SensorArea.A2,29,32),
                    BuildSlideArea(SensorArea.A1,33,35,true,true)
                },
                Const = 0.065f,
                ClassicConst = 0.1051f

            },
            new StaticSlideTable()
            {
                Name = "ppqq2",
                SlideCode = "1P3K2",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,5,7),
                    BuildSlideArea(SensorArea.C,9,13),
                    BuildSlideArea(SensorArea.B4,14,17),
                    BuildSlideArea(SensorArea.A3,20,25),
                    BuildSlideArea(SensorArea.A2,26,28,true,true),
                },
                Const = 0.086f,
                ClassicConst = 0.1292f
            },
            new StaticSlideTable()
            {
                Name = "ppqq3",
                SlideCode = "1P3K3",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,4,7),
                    BuildSlideArea(SensorArea.C,9,13),
                    BuildSlideArea(SensorArea.B4,14,17),
                    BuildSlideArea(SensorArea.A3,19,22,true,true),
                },
                Const = 0.157f,
                ClassicConst = 0.1774f
            },
            new StaticSlideTable()
            {
                Name = "ppqq4",
                SlideCode = "1P3P3K4",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,5,7),
                    BuildSlideArea(SensorArea.C,9,13),
                    BuildSlideArea(SensorArea.B4,14,17),
                    BuildSlideArea(SensorArea.A3,20,25),
                    BuildSlideArea(SensorArea.A2,28,33),
                    BuildSlideArea(SensorArea.B1,34,37),
                    BuildSlideArea(SensorArea.C,39,43),
                    BuildSlideArea(SensorArea.B4,44,46),
                    BuildSlideArea(SensorArea.A4,47,49,true,true),
                },
                Const = 0.065f,
                ClassicConst = 0.0796f
            },
            new StaticSlideTable()
            {
                Name = "ppqq5",
                SlideCode = "1P3P3K5",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,5,7),
                    BuildSlideArea(SensorArea.C,9,13),
                    BuildSlideArea(SensorArea.B4,14,17),
                    BuildSlideArea(SensorArea.A3,20,25),
                    BuildSlideArea(SensorArea.A2,28,33),
                    BuildSlideArea(SensorArea.B1,34,37),
                    BuildSlideArea(SensorArea.C,39,43),
                    BuildSlideArea(SensorArea.B5,44,46),
                    BuildSlideArea(SensorArea.A5,47,49,true,true),
                },
                Const = 0.065f,
                ClassicConst = 0.0796f
            },
            new StaticSlideTable()
            {
                Name = "ppqq6",
                SlideCode = "1P3K6",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,5,7),
                    BuildSlideArea(SensorArea.C,9,13),
                    BuildSlideArea(SensorArea.B4,14,17),
                    BuildSlideArea(SensorArea.A3,20,25),
                    BuildSlideArea(SensorArea.A2,28,33),
                    BuildSlideArea(SensorArea.B1,34,37),
                    BuildSlideArea(new SensorArea[] { SensorArea.C,SensorArea.B8 },38,40),
                    BuildSlideArea(new SensorArea[] { SensorArea.B7,SensorArea.B6 },42,44),
                    BuildSlideArea(SensorArea.A6,46,48,true,true),
                },
                Const = 0.067f,
                ClassicConst = 0.0519f
            },
            new StaticSlideTable()
            {
                Name = "ppqq7",
                SlideCode = "1P3K7",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,5,7),
                    BuildSlideArea(SensorArea.C,9,13),
                    BuildSlideArea(SensorArea.B4,14,17),
                    BuildSlideArea(SensorArea.A3,20,25),
                    BuildSlideArea(SensorArea.A2,28,33),
                    BuildSlideArea(SensorArea.B1,34,37),
                    BuildSlideArea(SensorArea.B8,38,42),
                    BuildSlideArea(SensorArea.A7,43,46,true,true),
                },
                Const = 0.079f,
                ClassicConst = 0.0559f
            },
            new StaticSlideTable()
            {
                Name = "ppqq8",
                SlideCode = "1P3K8",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(SensorArea.B1,5,7),
                    BuildSlideArea(SensorArea.C,9,13),
                    BuildSlideArea(SensorArea.B4,14,17),
                    BuildSlideArea(SensorArea.A3,20,25),
                    BuildSlideArea(SensorArea.A2,28,33),
                    BuildSlideArea(new SensorArea[] { SensorArea.B1,SensorArea.A1 },35,37),
                    BuildSlideArea(SensorArea.A8,38,41,true,true),
                },
                Const = 0.0626f,
                ClassicConst = 0.0885f
            },
            new StaticSlideTable()
            {
                Name = "L2",
                SlideCode = "1A7K2",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(new SensorArea[] { SensorArea.B8,SensorArea.A8 },6,10,false),
                    BuildSlideArea(SensorArea.A7,12,19),
                    BuildSlideArea(SensorArea.B8,21,24),
                    BuildSlideArea(SensorArea.B1,25,28),
                    BuildSlideArea(SensorArea.A2,29,32,true,true),
                },
                Const = 0.1f,
                ClassicConst = 0.1306f
            },
            new StaticSlideTable()
            {
                Name = "L3",
                SlideCode = "1A7K3",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(new SensorArea[] { SensorArea.B8,SensorArea.A8 },6,10,false),
                    BuildSlideArea(SensorArea.A7,12,18),
                    BuildSlideArea(SensorArea.B7,20,22),
                    BuildSlideArea(SensorArea.C,25,27),
                    BuildSlideArea(SensorArea.B3,28,31),
                    BuildSlideArea(SensorArea.A3,32,34,true,true),
                },
                Const = 0.104f,
                ClassicConst = 0.1222f
            },
            new StaticSlideTable()
            {
                Name = "L4",
                SlideCode = "1A7K4",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(new SensorArea[] { SensorArea.B8,SensorArea.A8 },6,10,false),
                    BuildSlideArea(SensorArea.A7,12,19),
                    BuildSlideArea(SensorArea.B6,21,24),
                    BuildSlideArea(SensorArea.B5,25,28),
                    BuildSlideArea(SensorArea.A4,29,32,true,true),
                },
                Const = 0.098f,
                ClassicConst = 0.1306f
            },
            new StaticSlideTable()
            {
                Name = "L5",
                SlideCode = "1A7K5",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,3),
                    BuildSlideArea(new SensorArea[] { SensorArea.B8,SensorArea.A8 },6,10,false),
                    BuildSlideArea(SensorArea.A7,12,18),
                    BuildSlideArea(new SensorArea[] { SensorArea.B6,SensorArea.A6 },21,24,false),
                    BuildSlideArea(SensorArea.A5,27,28,true,true),
                },
                Const = 0.105f,
                ClassicConst = 0.1451f
            },
            new StaticSlideTable()
            {
                Name = "s",
                SlideCode = "1B7B3K5",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B8,7,9),
                    BuildSlideArea(SensorArea.B7,10,12),
                    BuildSlideArea(SensorArea.C,14,17),
                    BuildSlideArea(SensorArea.B3,19,21),
                    BuildSlideArea(SensorArea.B4,22,25),
                    BuildSlideArea(SensorArea.A5,27,30,true,true),
                },
                Const = 0.13f,
                ClassicConst = 0.1296f
            },
            new StaticSlideTable()
            {
                Name = "pq1",
                SlideCode = "1P0K1",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B8,5, 8),
                    BuildSlideArea(SensorArea.B7,9,11),
                    BuildSlideArea(SensorArea.B6,12,14),
                    BuildSlideArea(SensorArea.B5,15,17),
                    BuildSlideArea(SensorArea.B4,19,21),
                    BuildSlideArea(SensorArea.B3,22,24),
                    BuildSlideArea(SensorArea.B2,25,29),
                    BuildSlideArea(SensorArea.A1,30,33,true,true),
                },
                Const = 0.095f,
                ClassicConst = 0.112f
            },
            new StaticSlideTable()
            {
                Name = "pq2",
                SlideCode = "1P0K2",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B8,5,8),
                    BuildSlideArea(SensorArea.B7,9,11),
                    BuildSlideArea(SensorArea.B6,12,14),
                    BuildSlideArea(SensorArea.B5,16,18),
                    BuildSlideArea(SensorArea.B4,19,21),
                    BuildSlideArea(SensorArea.B3,22,26),
                    BuildSlideArea(SensorArea.A2,27,30,true,true),
                },
                Const = 0.112f,
                ClassicConst = 0.1237f
            },
            new StaticSlideTable()
            {
                Name = "pq3",
                SlideCode = "1P0K3",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B8,5,8),
                    BuildSlideArea(SensorArea.B7,9,11),
                    BuildSlideArea(SensorArea.B6,12,14),
                    BuildSlideArea(SensorArea.B5,16,18),
                    BuildSlideArea(SensorArea.B4,20,23),
                    BuildSlideArea(SensorArea.A3,25,27,true,true),
                },
                Const = 0.125f,
                ClassicConst = 0.1381f
            },
            new StaticSlideTable()
            {
                Name = "pq4",
                SlideCode = "1P0K4",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B8,5,8),
                    BuildSlideArea(SensorArea.B7,9,11),
                    BuildSlideArea(SensorArea.B6,12,14),
                    BuildSlideArea(SensorArea.B5,16,20),
                    BuildSlideArea(SensorArea.A4,22,24,true,true),
                },
                Const = 0.139f,
                ClassicConst = 0.1562f
            },
            new StaticSlideTable()
            {
                Name = "pq5",
                SlideCode = "1P0K5",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B8,5,8),
                    BuildSlideArea(SensorArea.B7,9,12),
                    BuildSlideArea(SensorArea.B6,14,17),
                    BuildSlideArea(SensorArea.A5,19,21,true,true),
                },
                Const = 0.160f,
                ClassicConst = 0.18f
            },
            new StaticSlideTable()
            {
                Name = "pq6",
                SlideCode = "1P0K6",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B8,5,8),
                    BuildSlideArea(SensorArea.B7,9,11),
                    BuildSlideArea(SensorArea.B6,13,15),
                    BuildSlideArea(SensorArea.B5,16,18),
                    BuildSlideArea(SensorArea.B4,19,21),
                    BuildSlideArea(SensorArea.B3,22,24),
                    BuildSlideArea(SensorArea.B2,25,27),
                    BuildSlideArea(SensorArea.B1,28,30),
                    BuildSlideArea(SensorArea.B8,31,33),
                    BuildSlideArea(SensorArea.B7,35,38),
                    BuildSlideArea(SensorArea.A6,40,42,true,true),
                },
                Const = 0.080f,
                ClassicConst = 0.0873f
            },
            new StaticSlideTable()
            {
                Name = "pq7",
                SlideCode = "1P0K7",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B8,7,9),
                    BuildSlideArea(SensorArea.B7,10,12),
                    BuildSlideArea(SensorArea.B6,13,15),
                    BuildSlideArea(SensorArea.B5,16,18),
                    BuildSlideArea(SensorArea.B4,20,22),
                    BuildSlideArea(SensorArea.B3,23,25),
                    BuildSlideArea(SensorArea.B2,26,28),
                    BuildSlideArea(SensorArea.B1,30,32),
                    BuildSlideArea(SensorArea.B8,33,36),
                    BuildSlideArea(SensorArea.A7,37,40,true,true),
                },
                Const = 0.084f,
                ClassicConst = 0.0942f
            },
            new StaticSlideTable()
            {
                Name = "pq8",
                SlideCode = "1P0K8",
                JudgeQueue = new PredefinedSlideArea[]
                {
                    BuildSlideArea(SensorArea.A1,0,4),
                    BuildSlideArea(SensorArea.B8,5,8),
                    BuildSlideArea(SensorArea.B7,9,11),
                    BuildSlideArea(SensorArea.B6,12,14),
                    BuildSlideArea(SensorArea.B5,15,17),
                    BuildSlideArea(SensorArea.B4,19,21),
                    BuildSlideArea(SensorArea.B3,22,24),
                    BuildSlideArea(SensorArea.B2,25,27),
                    BuildSlideArea(SensorArea.B1,28,32),
                    BuildSlideArea(SensorArea.A8,33,36,true,true),
                },
                Const = 0.0895f,
                ClassicConst = 0.1024f
            },
        };
        readonly static StaticWifiTable WIFISLIDE_JUDGE_QUEUE = new StaticWifiTable
        {
            Name = "wifi",
            Left = new PredefinedSlideArea[] // L
            {
                BuildSlideArea(SensorArea.A1,0),
                BuildSlideArea(SensorArea.B8,2),
                BuildSlideArea(SensorArea.B7,4),
                BuildSlideArea(stackalloc SensorArea[]{ SensorArea.A6 , SensorArea.D6 },7,true,true)
            },
            Center = new PredefinedSlideArea[] // Center
            {
                BuildSlideArea(SensorArea.A1,0),
                BuildSlideArea(SensorArea.B1,2),
                BuildSlideArea(SensorArea.C,4),
                BuildSlideArea(stackalloc SensorArea[]{ SensorArea.A5 , SensorArea.B5 },7,true,true)
            },
            Right = new PredefinedSlideArea[] // R
            {
                BuildSlideArea(SensorArea.A1,0),
                BuildSlideArea(SensorArea.B2,2),
                BuildSlideArea(SensorArea.B3,4),
                BuildSlideArea(stackalloc SensorArea[]{ SensorArea.A4 , SensorArea.D5 },7,true,true)
            },
            Const = 0.162870f
        };
        readonly static StaticWifiTable WIFISLIDE_JUDGE_QUEUE_CLASSIC = new StaticWifiTable
        {
            Name = "wifi",
            Left = new PredefinedSlideArea[] // L
            {
                BuildSlideArea(SensorArea.A1,0),
                BuildSlideArea(SensorArea.B8,2),
                BuildSlideArea(SensorArea.B7,4),
                BuildSlideArea(stackalloc SensorArea[]{ SensorArea.A6 , SensorArea.D6 },7,true,true)
            },
            Center = new PredefinedSlideArea[] // Center
            {
                BuildSlideArea(SensorArea.A1,0),
                BuildSlideArea(SensorArea.B1,2),
                BuildSlideArea(SensorArea.C,7,true,false),
            },
            Right = new PredefinedSlideArea[] // R
            {
                BuildSlideArea(SensorArea.A1,0),
                BuildSlideArea(SensorArea.B2,2),
                BuildSlideArea(SensorArea.B3,4),
                BuildSlideArea(stackalloc SensorArea[]{ SensorArea.A4 , SensorArea.D5 },7,true,true)
            },
            Const = 0.2106f
        };
        /// <summary>The predefined tables indexed by the slide code of their shape starting at key 1.</summary>
        readonly static Dictionary<string, StaticSlideTable> SLIDE_TABLES_BY_SLIDE_CODE = SLIDE_TABLES.ToDictionary(x => x.SlideCode);
        /// <summary>
        /// Gets the name and the slide code, drawn from key 1, of every predefined slide table except the wifi tables,
        /// in declaration order, so that tools can build a slide of each predefined shape.
        /// </summary>
        public static IReadOnlyList<(string Name, string SlideCode)> PredefinedShapes { get; } = SLIDE_TABLES.Select(x => (x.Name, x.SlideCode)).ToArray();

        public static SlideTable? FindTableByName(string prefabName)
        {
            var predefinedTable = SLIDE_TABLES.Find(x => x.Name == prefabName);

            return predefinedTable?.Build();
        }
        /// <summary>
        /// Builds the predefined judge table of the shape drawn by a slide code, mirrored and rotated to the code's start
        /// key, so that the table of an official slide shape is used no matter how the shape is written.
        /// </summary>
        /// <param name="slideCode">The slide code without duration, for example <c>3K6</c> or <c>1P33K4</c>.</param>
        /// <returns>A new table owned by the caller, or <see langword="null"/> when no predefined table has this shape.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="slideCode"/> is not valid slide code.</exception>
        public static SlideTable? FindTableBySlideCode(string slideCode)
        {
            if (!TryMatch(slideCode, out var predefinedTable, out var isMirrored, out var rotation))
            {
                return null;
            }
            var table = predefinedTable.Build();
            // 与旧的 SlideDrop 相同：先关于 A1 镜像，再旋转到起点
            if (isMirrored)
            {
                table.Mirror();
            }
            if (rotation != 0)
            {
                table.Diff(rotation);
            }
            return table;
        }
        /// <summary>Finds the predefined table whose shape a slide code draws.</summary>
        /// <param name="slideCode">The slide code without duration, for example <c>3P9K5</c>.</param>
        /// <param name="tableName">Receives the table name, for example <c>circle7</c>, or an empty string when nothing matches.</param>
        /// <param name="isMirrored">Receives whether the shape is the mirror image of the table shape.</param>
        /// <param name="rotation">Receives the clockwise rotation, in keys, from key 1 to the start key of the code.</param>
        /// <returns><see langword="true"/> when a predefined table has this shape.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="slideCode"/> is not valid slide code.</exception>
        public static bool TryMatchSlideCode(string slideCode, out string tableName, out bool isMirrored, out int rotation)
        {
            var isFound = TryMatch(slideCode, out var predefinedTable, out isMirrored, out rotation);
            tableName = predefinedTable?.Name ?? string.Empty;
            return isFound;
        }
        /// <summary>Finds the predefined table of a slide code shape.</summary>
        /// <param name="slideCode">The slide code.</param>
        /// <param name="predefinedTable">Receives the table, or <see langword="null"/> when nothing matches.</param>
        /// <param name="isMirrored">Receives whether the shape is the mirror image of the table shape.</param>
        /// <param name="rotation">Receives the clockwise rotation, in keys, from key 1 to the start key of the code.</param>
        /// <returns><see langword="true"/> when a predefined table has this shape.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="slideCode"/> is not valid slide code.</exception>
        static bool TryMatch(string slideCode,
                             [NotNullWhen(true)] out StaticSlideTable? predefinedTable,
                             out bool isMirrored,
                             out int rotation)
        {
            var normalized = SlideCodeShape.Normalize(slideCode, out rotation);
            isMirrored = false;
            if (SLIDE_TABLES_BY_SLIDE_CODE.TryGetValue(normalized, out predefinedTable))
            {
                return true;
            }
            // 预定义表只收录一个方向（例如顺时针的 circle），镜像后再找一次
            if (SLIDE_TABLES_BY_SLIDE_CODE.TryGetValue(SlideCodeShape.Mirror(normalized), out predefinedTable))
            {
                isMirrored = true;
                return true;
            }
            return false;
        }
        public static WifiTable GetWifiTable(int startPos)
        {
            var judgeMode = MajEnv.UserSettings?.Judge.Mode ?? JudgeModeOption.Modern;
            var isModern = judgeMode == JudgeModeOption.Modern;
            var predefinedTable = isModern ? WIFISLIDE_JUDGE_QUEUE : WIFISLIDE_JUDGE_QUEUE_CLASSIC;
            var table = predefinedTable.Build();
            var diff = Math.Abs(1 - startPos);

            if (diff != 0)
            {
                table.Diff(diff);
            }

            return table;
        }
        static PredefinedSlideArea BuildSlideArea(SensorArea type, int arrowProgress, bool isSkippable = true, bool isLast = false)
        {
            ReadOnlySpan<SensorArea> areaInfos = stackalloc SensorArea[]
            {
                type
            };
            var a = new PredefinedSlideArea(areaInfos)
            {
                ArrowProgressWhenOn = arrowProgress,
                ArrowProgressWhenFinished = arrowProgress,
                IsSkippable = isSkippable,
                IsLast = isLast
            };

            return a;
        }
        static PredefinedSlideArea BuildSlideArea(SensorArea type, int progressWhenOn, int progressWhenFinished, bool isSkippable = true, bool isLast = false)
        {
            ReadOnlySpan<SensorArea> areaInfos = stackalloc SensorArea[]
            {
                type
            };
            var a = new PredefinedSlideArea(areaInfos)
            {
                ArrowProgressWhenOn = progressWhenOn,
                ArrowProgressWhenFinished = progressWhenFinished,
                IsSkippable = isSkippable,
                IsLast = isLast
            };

            return a;
        }
        static PredefinedSlideArea BuildSlideArea(ReadOnlySpan<SensorArea> type, int arrowProgress, bool isSkippable = true, bool isLast = false)
        {
            var a = new PredefinedSlideArea(type)
            {
                ArrowProgressWhenOn = arrowProgress,
                ArrowProgressWhenFinished = arrowProgress,
                IsSkippable = isSkippable,
                IsLast = isLast
            };

            return a;
        }
        static PredefinedSlideArea BuildSlideArea(ReadOnlySpan<SensorArea> type, int progressWhenOn, int progressWhenFinished, bool isSkippable = true, bool isLast = false)
        {
            var a = new PredefinedSlideArea(type)
            {
                ArrowProgressWhenOn = progressWhenOn,
                ArrowProgressWhenFinished = progressWhenFinished,
                IsSkippable = isSkippable,
                IsLast = isLast
            };

            return a;
        }
    }
}
