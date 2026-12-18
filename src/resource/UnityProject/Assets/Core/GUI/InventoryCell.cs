#nullable disable
namespace Aura.Core.Api.GUI
{
    /// <summary>A half-open visible interval. Keep the complete data outside the view pool.</summary>
    public readonly struct CollectionRange
    {
        public int First { get; }
        public int End { get; }
        public int Count=>End-First;
        CollectionRange(int first,int end){First=first;End=end;}

        public static CollectionRange Slots(int total,int first,int capacity)
        {
            if(total<0||capacity<1)throw new System.ArgumentOutOfRangeException();
            first=System.Math.Max(0,System.Math.Min(first,total));
            return new CollectionRange(first,first+System.Math.Min(total-first,capacity));
        }

        public static CollectionRange Page(int total,int page,int capacity)
        {
            if(total<0||capacity<1)throw new System.ArgumentOutOfRangeException();
            int last=total==0?0:(total-1)/capacity;
            return Slots(total,System.Math.Max(0,System.Math.Min(page,last))*capacity,capacity);
        }

        public static CollectionRange Rows(int total,int columns,double rowHeight,double offset,double height,int overscan=1)
        {
            if(total<0||columns<1||!(rowHeight>0)||!(height>=0)||overscan<0||
                double.IsNaN(offset)||double.IsInfinity(offset)||double.IsInfinity(rowHeight)||double.IsInfinity(height))
                throw new System.ArgumentOutOfRangeException();
            int Bound(double rows)=>(int)System.Math.Min(total,System.Math.Max(0,rows*columns));
            return new CollectionRange(Bound(System.Math.Floor(offset/rowHeight)-overscan),
                Bound(System.Math.Ceiling((offset+height)/rowHeight)+overscan));
        }
    }

    /// <summary>A cell on a fitted collection sheet. Geometry uses the sheet's logical units.</summary>
    public sealed class InventoryCell
    {
        public const string InspectAction="Inspect";
        public static bool Compact(int width,int height)=>width>0&&height>0&&(width<1440||height<810);
        public string Key,Kind="Button",Role="Standard",Style="",Text="",Prompt="",Art="",ArtKind="";
        public string Cost="",Note="",Tag="",Badge="",DragGroup="",Identity="";
        public string Emphasis="";
        public int X,Y,W,H,Rank,Size;
        public bool Selected,Enabled=true,AllowInspect,Curse;
        /// <summary>True when this image was explicitly requested for inspection.</summary>
        public bool Inspecting;
        // Form fields, custom actions and free-flowing text keep their own editing and layout rules.
        internal bool IsTile=>Style is "Card" or "Large" or "Mini" or "Line" or "Relic" or "Slot" or "Icon" or "Preview" or "Bench";
        internal (string,string,int,int,string,string,bool) Shape=>(Style,Kind,W,H,Role,DragGroup,AllowInspect);
        internal bool SameTarget(InventoryCell other)=>other!=null&&Key==other.Key&&ArtKind==other.ArtKind&&
            Art==other.Art&&Identity==other.Identity;
        internal bool CanUpdateValue(InventoryCell other)
        {
            if(!SameTarget(other)||Kind!=other.Kind||Role!=other.Role||Style!=other.Style||Size!=other.Size||
                X!=other.X||W!=other.W||AllowInspect||other.AllowInspect||DragGroup!=""||other.DragGroup!="")return false;
            if(Kind=="Text"&&Style=="Bar")return true;
            if(H!=other.H)return false;
            if(Kind=="Text"&&Style is "Muted" or "Center" or "Right" or "Mint" or "Gold")
                return !string.IsNullOrEmpty(Text)&&!string.IsNullOrEmpty(other.Text);
            return Y==other.Y&&Prompt==other.Prompt&&
                (Kind=="ConfirmedInput"||Kind=="Button"&&Style=="Segment"&&Selected==other.Selected);
        }
        public bool Matches(InventoryCell other)=>other!=null&&Key==other.Key&&Kind==other.Kind&&Style==other.Style&&
            X==other.X&&Y==other.Y&&W==other.W&&H==other.H&&Rank==other.Rank&&Size==other.Size&&Curse==other.Curse&&Inspecting==other.Inspecting&&
            Cost==other.Cost&&Note==other.Note&&Tag==other.Tag&&Badge==other.Badge&&Emphasis==other.Emphasis&&DragGroup==other.DragGroup&&
            Identity==other.Identity&&Art==other.Art&&ArtKind==other.ArtKind&&Selected==other.Selected&&AllowInspect==other.AllowInspect&&
            (Kind=="Search"||Text==other.Text&&Prompt==other.Prompt&&Enabled==other.Enabled);
    }
}
