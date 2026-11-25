using System;
using System.Reflection;
using CW.Bots.Core;
using Xunit;

namespace CW.Bots.Tests
{
    public class FastAccessTests
    {
        private enum Kind { A, B = 7 }

        private class Body
        {
            private int _hp = 42;
            public string Name = "bob";
            public Kind Kind = Kind.B;
            private static float _shared = 1.5f;
            public readonly int Fixed = 9;
            public const int Limit = 5;
            public int Hp { get { return _hp; } }
            public static float Shared { get { return _shared; } }
        }

        private sealed class Tank : Body { }

        private struct Vec
        {
            public float X;
        }

        private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        [Fact]
        public void ReadsPrivateAndPublicFields()
        {
            FastField hp = typeof(Body).GetField("_hp", All);
            FastField name = typeof(Body).GetField("Name", All);
            FastField kind = typeof(Body).GetField("Kind", All);
            var b = new Tank();
            Assert.True(hp.IsFast);
            Assert.Equal(42, (int)hp.GetValue(b));
            Assert.Equal("bob", (string)name.GetValue(b));
            Assert.Equal(7, (int)kind.GetValue(b));
        }

        [Fact]
        public void WritesFields()
        {
            FastField hp = typeof(Body).GetField("_hp", All);
            FastField name = typeof(Body).GetField("Name", All);
            var b = new Body();
            hp.SetValue(b, 7);
            name.SetValue(b, "al");
            Assert.Equal(7, b.Hp);
            Assert.Equal("al", b.Name);
        }

        [Fact]
        public void StaticAndReadonlyAndStructFields()
        {
            FastField shared = typeof(Body).GetField("_shared", All);
            Assert.Equal(1.5f, (float)shared.GetValue(null));
            shared.SetValue(null, 2.5f);
            Assert.Equal(2.5f, Body.Shared);
            shared.SetValue(null, 1.5f);

            FastField fixedField = typeof(Body).GetField("Fixed", All);
            Assert.Equal(9, (int)fixedField.GetValue(new Body()));

            FastField x = typeof(Vec).GetField("X", All);
            object boxed = new Vec { X = 3f };
            Assert.Equal(3f, (float)x.GetValue(boxed));

            FastField limit = typeof(Body).GetField("Limit", All);
            Assert.False(limit.IsFast);
            Assert.Equal(5, (int)limit.GetValue(null));
        }

        [Fact]
        public void NullFieldStaysNull()
        {
            FastField none = (FieldInfo)null;
            Assert.Null(none);
        }

        [Fact]
        public void WrongTargetTypeThrowsLikeReflection()
        {
            FastField hp = typeof(Body).GetField("_hp", All);
            Assert.ThrowsAny<Exception>(() => hp.GetValue("not a body"));
        }
    }
}
