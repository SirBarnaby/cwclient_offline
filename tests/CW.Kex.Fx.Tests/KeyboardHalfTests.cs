using CW.Kex.Couch;
using Xunit;
using K = CW.Kex.Couch.KeyboardHalf.K;

namespace CW.Kex.Fx.Tests
{
    public class KeyboardHalfTests
    {
        [Fact]
        public void A_saved_keyboard_names_its_device_and_part()
        {
            Half h;
            Assert.Equal("HID#VID_1", KeyboardHalf.Device("HID#VID_1|arrows", out h));
            Assert.Equal(Half.Arrows, h);
            Assert.Equal("HID#VID_1", KeyboardHalf.Device("HID#VID_1|wasd", out h));
            Assert.Equal(Half.Wasd, h);
            Assert.Equal("HID#VID_1", KeyboardHalf.Device("HID#VID_1", out h));
            Assert.Equal(Half.Whole, h);
            Assert.Equal(string.Empty, KeyboardHalf.Device("", out h));
            Assert.Equal(Half.None, h);
            Assert.Equal("x|arrows", KeyboardHalf.Spec("x", Half.Arrows));
            Assert.Equal("x", KeyboardHalf.Spec("x", Half.Whole));
        }

        [Fact]
        public void Every_key_plays_for_exactly_one_of_two_players_sharing()
        {
            for (int key = 1; key < 330; key++)
                Assert.True(KeyboardHalf.Plays(Half.Wasd, key) ^ KeyboardHalf.Plays(Half.Arrows, key), "key " + key);
        }

        [Fact]
        public void The_game_keys_stay_on_the_wasd_side()
        {
            foreach (int key in new[] { K.A, K.A + 22 /* w */, K.A + 18 /* s */, K.A + 3 /* d */, K.Space, K.LeftShift, K.LeftControl, K.Tab, K.Escape, K.Alpha0 + 1, K.A + 6 /* g */, K.A + 17 /* r */ })
                Assert.True(KeyboardHalf.Plays(Half.Wasd, key), "key " + key);
        }

        [Fact]
        public void The_arrows_side_moves_jumps_crouches_and_fires()
        {
            Assert.Equal("up", KeyboardHalf.Action(K.UpArrow));
            Assert.Equal("left", KeyboardHalf.Action(K.LeftArrow));
            Assert.Equal("jump", KeyboardHalf.Action(K.Return));
            Assert.Equal("sit", KeyboardHalf.Action(K.RightControl));
            Assert.Equal("walk", KeyboardHalf.Action(K.RightShift));
            Assert.Equal("fire", KeyboardHalf.Action(K.Keypad0));
            Assert.Equal("reload", KeyboardHalf.Action(K.Slash));
            Assert.Equal("escape", KeyboardHalf.Action(K.Backspace));
            int x, y;
            Assert.True(KeyboardHalf.Look(K.Keypad4, out x, out y));
            Assert.Equal(-1, x);
            Assert.Null(KeyboardHalf.Action(K.Keypad4));
        }

        [Fact]
        public void Every_arrows_side_key_has_a_job_or_looks()
        {
            for (int key = 1; key < 330; key++)
            {
                if (!KeyboardHalf.OnArrowsSide(key) || key == K.Numlock || key == K.KeypadEquals) continue;
                int x, y;
                Assert.True(KeyboardHalf.Action(key) != null || KeyboardHalf.Look(key, out x, out y), "key " + key);
            }
        }

        [Fact]
        public void The_rest_of_a_shared_keyboard()
        {
            Assert.Equal(Half.Wasd, KeyboardHalf.Rest(Half.Arrows));
            Assert.Equal(Half.Arrows, KeyboardHalf.Rest(Half.Wasd));
            Assert.Equal(Half.None, KeyboardHalf.Rest(Half.Whole));
            Assert.Equal(Half.Whole, KeyboardHalf.Rest(Half.None));
        }
    }
}
