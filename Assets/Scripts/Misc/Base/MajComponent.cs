using System.Runtime.CompilerServices;
using UnityEngine;
#nullable enable
namespace MajdataPlay
{
    public abstract class MajComponent : MajBehaviour, IMajComponent
    {
        /// <summary>
        /// This property is used to control the life cycle of components derived from MajComponent
        /// <para>it will not modify the activeSelf property of GameObject</para>
        /// </summary>
        [field: SerializeField]
        public bool Active { get; set; } = true;
        public int InstanceID
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                if (_instanceID == -1)
                {
                    _instanceID = GetInstanceID();
                }
                return _instanceID;
            }
        }
        public string Tag
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _tag;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                _gameObject.tag = value;
                _tag = value;
            }
        }
        /// <summary>
        /// Provides a cached GameObject instance
        /// </summary>
        public GameObject GameObject
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return _gameObject;
            }
        }
        /// <summary>
        /// Provides a cached Transform instance
        /// </summary>
        public Transform Transform
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return _transform;
            }
        }


        private int _instanceID = -1;
        private string _tag = string.Empty;
        private GameObject _gameObject;
        private Transform _transform;

        protected override void Awake()
        {
            base.Awake();
            _gameObject = gameObject;
            _transform = transform;
            _tag = _gameObject.tag;
            _instanceID = GetInstanceID();
            Active = _gameObject.activeSelf;
        }
        /// <summary>
        /// Sets whether the camera renders this GameObject
        /// </summary>
        /// <param name="state"></param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public virtual void SetActive(bool state)
        {
            Active = state;
        }
    }
}
