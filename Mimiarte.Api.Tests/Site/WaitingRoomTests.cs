using Mimiarte.Api.Services.Site;
using Xunit;

namespace Mimiarte.Api.Tests.Site
{
    public class WaitingRoomTests
    {
        private static readonly DateTime T0 = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void Eteinte_tout_le_monde_entre()
        {
            var room = new WaitingRoom();
            for (var i = 0; i < 5; i++) Assert.True(room.Check($"visiteur-{i}", false, 2, T0).Admitted);
            Assert.Equal((5, 0), room.Counts(T0));
        }

        [Fact]
        public void Allumee_au_dela_des_places_rang_dans_la_file_premier_arrive_premier_entre()
        {
            var room = new WaitingRoom();
            Assert.True(room.Check("visiteur-a", true, 2, T0).Admitted);
            Assert.True(room.Check("visiteur-b", true, 2, T0).Admitted);
            var c = room.Check("visiteur-c", true, 2, T0);
            var d = room.Check("visiteur-d", true, 2, T0);
            Assert.False(c.Admitted); Assert.Equal(1, c.Position);
            Assert.False(d.Admitted); Assert.Equal(2, d.Position); Assert.Equal(2, d.Waiting);

            // « a » part (plus de signal) ; « b » et la file restent présents : « c » entre, « d » passe 1er.
            var later = T0 + WaitingRoom.SeatTimeout + TimeSpan.FromSeconds(1);
            room.Check("visiteur-b", true, 2, later);
            Assert.True(room.Check("visiteur-c", true, 2, later).Admitted);
            var d2 = room.Check("visiteur-d", true, 2, later);
            Assert.False(d2.Admitted); Assert.Equal(1, d2.Position);
        }

        [Fact]
        public void Un_visiteur_deja_entre_qui_revient_vite_ne_refait_pas_la_queue()
        {
            var room = new WaitingRoom();
            room.Check("visiteur-a", true, 1, T0);
            var back = T0 + TimeSpan.FromMinutes(5);   // parti payer, place libérée entre-temps
            Assert.True(room.Check("visiteur-a", true, 1, back).Admitted);
        }

        [Fact]
        public void Eteindre_la_salle_fait_entrer_toute_la_file()
        {
            var room = new WaitingRoom();
            room.Check("visiteur-a", true, 1, T0);
            Assert.False(room.Check("visiteur-b", true, 1, T0).Admitted);
            Assert.True(room.Check("visiteur-c", false, 1, T0).Admitted);
            Assert.True(room.Check("visiteur-b", true, 1, T0).Admitted);
            Assert.Equal(0, room.Counts(T0).Waiting);
        }

        [Fact]
        public void Page_fermee_en_file_le_rang_est_perdu()
        {
            var room = new WaitingRoom();
            room.Check("visiteur-a", true, 1, T0);
            room.Check("visiteur-b", true, 1, T0);
            var later = T0 + WaitingRoom.QueueTimeout + TimeSpan.FromSeconds(1);
            room.Check("visiteur-a", true, 1, later);
            var c = room.Check("visiteur-c", true, 1, later);
            Assert.Equal(1, c.Position);
        }
    }
}
