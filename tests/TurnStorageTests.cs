using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock
{
    internal sealed partial class TravelTable
    {
        [ThreadStatic] internal static bool ForceMapped;
        static partial void TestStorage(ref bool mapped) => mapped |= ForceMapped;
        internal FileStream BackingFileForTest() => BackingFiles.TryGetValue(_view!,out var file)
            ? file : throw new InvalidOperationException("Backing file no longer owned.");
    }
}

namespace Megablock.Tests
{
    public sealed class TurnStorageTests
    {
        [Fact]
        public void SameDevelopingTurnWithFileBackedStorage()
        {
            OutcomeFingerprint Run(bool mapped)
            {
                var s=Start(6,4);
                for (int y=0;y<4;y++)
                for (int x=0;x<6;x++)
                    Place(s,x,y,x<4 ? 4500 : 500,x>=3 ? 2500 : 0,200,2000);
                Place(s,7,6,100,150,20,50);
                TravelTable.ForceMapped=mapped;
                try
                {
                    var snapshot=new TurnSnapshot(s.City,s.Library);
                    var turn=snapshot.Calculate(evolve:true);
                    Assert.Equal(mapped,turn.Plan.Congestion!.Routes.PackedBytes>0);
                    Assert.True(turn.Fractional && turn.NetworkMode==NetworkMode.Spillback);
                    Assert.True(turn.Plan.ShoppingFeedback);
                    Assert.True(snapshot.Commit(s,turn));
                    return OutcomeFingerprint.Capture(s.City,turn);
                }
                finally { TravelTable.ForceMapped=false; }
            }
            Assert.Equal(Run(false),Run(true));
        }

        [Fact]
        public void ReverseViewKeepsDeleteOnCloseHandleAndContents()
        {
            static TravelTable CreateReverseView()
            {
                var table=TravelTable.Create(137,mapped:true);
                for (int h=0;h<table.Length;h++)
                    table.SetRow(h,Enumerable.Range(0,table.Length).Select(j=>h*1000d+j).ToArray());
                return table.Transpose();
            }

            var reverse=CreateReverseView();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var file=reverse.BackingFileForTest();
            Assert.True(file.CanRead && file.CanWrite);
            var read=reverse.RowReader();
            for (int j=0;j<reverse.Length;j++)
            {
                var row=read(j);
                for (int h=0;h<reverse.Length;h++) Assert.Equal(h*1000d+j,row[h]);
            }
        }

        [Fact]
        public void DirectedFreeCostsRemainIndependentOfRepricedCopies()
        {
            var a=TravelTable.Create(3,mapped:true);
            a[0][1]=double.PositiveInfinity;
            a[1][0]=51.125;
            a[2][1]=double.NaN;
            var back=a.Transpose();
            var priced=back.Copy(default);
            priced[0][1]+=100;
            Assert.Equal(51.125,back[0][1]);
            Assert.Equal(151.125,priced[0][1]);
            Assert.True(double.IsPositiveInfinity(back[1][0]));
            Assert.True(double.IsNaN(priced[1][2]));
        }

        [Fact]
        public void FirstAcceptedOfferDeterminesDonorOrderAcrossPasses()
        {
            var rows=new AssignmentRows(3,3);
            rows.Add(1,0,2);
            rows.Add(0,0,4);
            rows.Add(1,0,1);
            double[] waiting=[0,0,3], vacancies=[0,3,3];
            double recovered=WorkAccess.Exchange(rows,waiting,vacancies,
                (h,j)=>j==0 || h==0 && j==1 || h==1 && j==2,(_,_)=>1,default);
            Assert.Equal(3,recovered);
            Assert.Equal(3,rows.Get(1,2));
            Assert.Equal(4,rows.Get(0,0));
            Assert.Equal(3,rows.Get(2,0));
            Assert.Equal(0,rows.Get(1,0));
        }

        [Fact]
        public void SeparatePayLimitsSurviveAlternatingHomes()
        {
            var bids=new PayBids(2,2,(h,k)=>10*(1+h+k));
            bids.Book(0,0,2);
            bids.Book(1,0,12);
            Assert.Equal(8,bids.Room(0,0));
            Assert.Equal(18,bids.Room(1,1));
            bids.Book(1,1,16);
            Assert.Equal(8,bids.Room(0,0));
            Assert.Equal(2,bids.Room(1,0));
        }

        [Fact]
        public void FrozenOffersSurviveSpillingAndShorterSubsequentPass()
        {
            using var buffer=new ProposalBuffer();
            foreach (int count in new[]{600000,300000,12})
            {
                buffer.Start();
                for (int i=0;i<count;i++)
                {
                    buffer.Pending.Add((i,3,1d/(i+1)));
                    buffer.FlushIfFull();
                }
                Assert.Equal(count,buffer.Count);
                int seen=0;
                buffer.Accept((i,j,w)=>
                {
                    if (i!=seen++ || j!=3 || w!=1d/(i+1)) throw new InvalidDataException();
                },default);
                Assert.Equal(count,seen);
            }
        }
    }
}
