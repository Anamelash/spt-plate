using PLATE.Client.Ballistics;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The per-projectile record, keyed on the projectile object. Plain objects stand
    /// in for shots: the table never looks inside its key.
    /// </summary>
    public class ProjectileStateTests
    {
        private const string Victim = "victim-1";
        private const string Panel = "panel-item-1";

        [Fact]
        public void A_panel_paid_on_the_parent_is_paid_for_its_child_and_for_no_one_else()
        {
            var parent = new object();
            var child = new object();
            var stranger = new object();

            ProjectileState.MarkPanelPaid(parent, Panel);
            ProjectileState.InheritPanelsPaid(parent, child);

            Assert.True(ProjectileState.IsPanelPaid(parent, Panel));
            Assert.True(ProjectileState.IsPanelPaid(child, Panel));
            Assert.False(ProjectileState.IsPanelPaid(child, "another-item"));
            Assert.False(ProjectileState.IsPanelPaid(stranger, Panel));
        }

        [Fact]
        public void Inheriting_from_a_projectile_that_paid_nothing_changes_nothing()
        {
            var parent = new object();
            var child = new object();
            ProjectileState.MarkPanelPaid(child, Panel);

            ProjectileState.InheritPanelsPaid(parent, child);

            Assert.True(ProjectileState.IsPanelPaid(child, Panel));
            Assert.False(ProjectileState.IsPanelPaid(parent, Panel));
        }

        [Fact]
        public void Marking_the_same_panel_twice_is_one_mark()
        {
            var shot = new object();
            ProjectileState.MarkPanelPaid(shot, Panel);
            ProjectileState.MarkPanelPaid(shot, Panel);

            Assert.True(ProjectileState.IsPanelPaid(shot, Panel));
            ProjectileState.Forget(shot);
            Assert.False(ProjectileState.IsPanelPaid(shot, Panel));
        }

        [Fact]
        public void Null_and_empty_ids_are_never_paid()
        {
            var shot = new object();
            ProjectileState.MarkPanelPaid(shot, "");
            ProjectileState.MarkPanelPaid(null, Panel);

            Assert.False(ProjectileState.IsPanelPaid(shot, ""));
            Assert.False(ProjectileState.IsPanelPaid(shot, null));
            Assert.False(ProjectileState.IsPanelPaid(null, Panel));
        }

        /// <summary>
        /// The continuation is of the part whose flesh was crossed, which is what the
        /// caller passes — a back plate's child continues into the abdomen it hangs over,
        /// not into the chest the plate is filed under.
        /// </summary>
        [Fact]
        public void A_continuation_is_of_one_part_of_one_body()
        {
            var child = new object();
            const int stomach = 3;
            const int chest = 2;

            ProjectileState.SetContinuation(child, Victim, stomach);

            Assert.True(ProjectileState.IsContinuationOf(child, Victim, stomach));
            Assert.False(ProjectileState.IsContinuationOf(child, Victim, chest));
            Assert.False(ProjectileState.IsContinuationOf(child, "someone-else", stomach));
            Assert.False(ProjectileState.IsContinuationOf(new object(), Victim, stomach));
        }

        [Fact]
        public void Forgetting_drops_the_continuation_with_everything_else()
        {
            var shot = new object();
            ProjectileState.SetContinuation(shot, Victim, 2);
            ProjectileState.SetX(shot, 0.3f);

            ProjectileState.Forget(shot);

            Assert.False(ProjectileState.IsContinuationOf(shot, Victim, 2));
            Assert.False(ProjectileState.TryGetX(shot, out _));
        }

        /// <summary>
        /// Out through the back face of one box of a part, the bullet is still the crossing
        /// of that part: its child meeting another box of it (the pelvis under the abdomen's
        /// halves) is the same wound (docs/MODEL.md, rule 5). A parent that was crossing
        /// nothing passes nothing on.
        /// </summary>
        [Fact]
        public void The_child_of_an_exit_carries_the_crossing_on()
        {
            const int stomach = 2;
            var entering = new object();
            var exiting = new object();
            var after = new object();
            ProjectileState.SetContinuation(exiting, Victim, stomach);

            ProjectileState.InheritContinuation(exiting, after);
            Assert.True(ProjectileState.IsContinuationOf(after, Victim, stomach));

            var fresh = new object();
            ProjectileState.InheritContinuation(entering, fresh);
            Assert.False(ProjectileState.IsContinuationOf(fresh, Victim, stomach));
            Assert.False(ProjectileState.TryGetX(fresh, out _));
        }
    }
}
