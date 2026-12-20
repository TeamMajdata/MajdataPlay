using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.IO
{
    public class AudioManager { public int VolumeReads, Previews; public void ReadVolumeFromSettings() => VolumeReads++; public void PlaySFX(string name) => Previews++; }
}
