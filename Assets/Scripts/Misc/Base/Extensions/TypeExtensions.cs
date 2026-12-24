using System;
#nullable enable
namespace MajdataPlay
{
    public static class TypeExtensions
    {
        public static bool IsIntType(this Type source)
        {
            var isSignedWord = source == typeof(int) || source == typeof(long) || source == typeof(short);
            if (isSignedWord)
            {
                return true;
            }
            var isUnsigned = source == typeof(byte) || source == typeof(uint) || source == typeof(ulong)
                || source == typeof(ushort);
            return isUnsigned || source == typeof(sbyte);
        }
        public static bool IsFloatType(this Type source)
        {
            return source == typeof(float) || source == typeof(double) ||
                   source == typeof(decimal);
        }
    }
}