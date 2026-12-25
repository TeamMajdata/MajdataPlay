using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Touch;
public sealed class TouchHoldGroup
{
    public float Percent
    {
        get
        {
            if (_memberCount == 0)
            {
                return 0f;
            }
            return _triggeredCount / (float)_memberCount;
        }
    }
    public object[] Members 
    { 
        get
        {
            return _members;
        }
        set
        {
            _members = value ?? Array.Empty<IStatefulNote>();
            _triggeredMembers = new(_members.Length);
            _triggeredCount = 0;
            _memberCount = _members.Length;
        }
    }

    object[] _members = Array.Empty<IStatefulNote>();
    HashSet<int> _triggeredMembers = new();
    int _triggeredCount = 0;
    int _memberCount = 0;

    /// <summary>Updates the tracked contact before testing the group's held proportion.</summary>
    /// <param name="instanceId">The unique member within this group.</param>
    /// <param name="on">Whether the member's own sensor is pressed.</param>
    /// <returns>Whether this member or a majority of the group is held.</returns>
    internal bool UpdateTrigger(int instanceId, bool on)
    {
        if (on)
        {
            RegisterTrigger(instanceId);
        }
        else
        {
            UnregisterTrigger(instanceId);
        }
        on |= Percent > 0.5f;
        return on;
    }

    public void RegisterTrigger(int instanceID)
    {
        if(_triggeredMembers.Add(instanceID))
        {
            _triggeredCount++;
        }
    }
    public void UnregisterTrigger(int instanceID)
    {
        if(_triggeredMembers.Remove(instanceID))
        {
            _triggeredCount--;
        }     
    }
    public void Exit()
    {
        _memberCount--;
    }
}
