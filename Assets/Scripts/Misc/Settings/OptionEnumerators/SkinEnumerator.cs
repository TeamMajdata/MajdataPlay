using Cysharp.Threading.Tasks;
using MajdataPlay.Collections;
using System.Linq;

#nullable enable
namespace MajdataPlay.Settings.OptionEnumerators;
public sealed class SkinEnumerator : OptionEnumeratorBase, IOptionEnumerator
{
    int _lastValueIndex = 0;
    SkinManager _skinManager = null!;
    public override bool MoveNext()
    {
        if (IsReadOnly)
        {
            return false;
        }
        base.MoveNext();
        SetSkin();
        _lastValueIndex = ValueIndex;
        return true;
    }
    public override bool MovePrevious()
    {
        if (IsReadOnly)
        {
            return false;
        }
        base.MovePrevious();
        SetSkin();
        _lastValueIndex = ValueIndex;
        return true;
    }
    /// <summary>Applies the selected name only if that skin is still installed.</summary>
    private void SetSkin()
    {
        if (_lastValueIndex == ValueIndex || OptionValues[ValueIndex] is not string skinName)
        {
            return;
        }
        _skinManager.ApplySkinFromSettingsAsync(skinName).Forget();
    }
    /// <summary>
    /// Lists the loaded skins and selects the current one.
    /// </summary>
    /// <remarks>
    /// Without loaded skins the option becomes a read-only placeholder; the stored skin name is kept.
    /// </remarks>
    protected override void InitInternal()
    {
        _skinManager = MajInstances.SkinManager;
        var skinNames = _skinManager.LoadedSkins.Select(x => x.Name)
                                                .ToArray();
        if (skinNames.Length == 0)
        {
            IsReadOnly = true;
            OptionValues = new object[] { "Unavailable" };
            ValueIndex = 0;
            _lastValueIndex = 0;
            InitValueTexts();
            return;
        }
        var currentSkin = _skinManager.SelectedSkin;
        OptionValues = skinNames;
        ValueTexts = skinNames;
        LocalizedValueTexts = skinNames;
        var currentIndex = skinNames.FindIndex(x => x == currentSkin.Name);
        if(currentIndex == -1)
        {
            currentIndex = 0;
        }
        ValueIndex = currentIndex;
        _lastValueIndex = currentIndex;
    }
}
