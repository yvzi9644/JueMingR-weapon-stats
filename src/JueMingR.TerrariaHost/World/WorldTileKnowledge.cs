using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.World
{
    // Tile allocation is not network knowledge: vanilla backgrounds can make
    // default Tiles before section data arrives. These game-thread predicates
    // read the original ACK owner; they neither request nor allocate terrain.
    internal static class WorldTileKnowledge
    {
        internal static bool CellKnown(int x,int y)
        {return Main.tile!=null && x>=0 && y>=0 && x<Main.maxTilesX && y<Main.maxTilesY && (Main.netMode!=1 || Main.sectionManager!=null && Main.sectionManager.TileLoaded(x,y));}

        // Exclusive scan bounds, including vanilla's defined empty clipped
        // scans. A cached geometric proof needs section checks, not a second
        // walk over its cells; at most the intersected sections are visited.
        internal static bool RegionKnown(int left,int top,int right,int bottom)
        {
            if(Main.tile==null)return false;
            if(right<=left || bottom<=top)return true;
            if(left<0 || top<0 || right>Main.maxTilesX || bottom>Main.maxTilesY)return false;
            if(Main.netMode!=1)return true;
            var sections=Main.sectionManager;if(sections==null)return false;
            int lastX=Netplay.GetSectionX(right-1),lastY=Netplay.GetSectionY(bottom-1);
            for(int x=Netplay.GetSectionX(left);x<=lastX;x++)for(int y=Netplay.GetSectionY(top);y<=lastY;y++)if(!sections.SectionLoaded(x,y))return false;
            return true;
        }

        internal static Point? FirstUnknownSection(Rectangle bounds)
        {
            if (Main.netMode != 1 || Main.tile == null) return null;
            bounds = Rectangle.Intersect(bounds, new Rectangle(0, 0, Main.maxTilesX, Main.maxTilesY));
            if (bounds.Width <= 0 || bounds.Height <= 0) return null;
            for (int x = Netplay.GetSectionX(bounds.Left); x <= Netplay.GetSectionX(bounds.Right - 1); x++)
                for (int y = Netplay.GetSectionY(bounds.Top); y <= Netplay.GetSectionY(bounds.Bottom - 1); y++)
                    if (Main.sectionManager?.SectionLoaded(x, y) != true)
                        return new Point(Math.Max(bounds.Left, x * Main.sectionWidth),
                            Math.Max(bounds.Top, y * Main.sectionHeight));
            return null;
        }
    }

    // A bounded read lease belongs to this physical world/network source.
    // Session/target eligibility remains with its existing consumer. This is
    // a value identity, not a new revision owner or a serialized worker page.
    internal readonly struct WorldTileSource
    {
        private readonly object tiles,sections,connection,socket,world;
        private readonly int width,height,mode,worldId;
        private readonly Guid uniqueId;
        private WorldTileSource(object tiles,object sections,object connection,object socket,object world,int width,int height,int mode,int worldId,Guid uniqueId)
        {this.tiles=tiles;this.sections=sections;this.connection=connection;this.socket=socket;this.world=world;this.width=width;this.height=height;this.mode=mode;this.worldId=worldId;this.uniqueId=uniqueId;}
        internal static WorldTileSource Capture()
        {
            var client=Main.netMode==1?Netplay.Connection:null;
            // The world owner can be cleared while the retiring tile array
            // remains installed. Native Main.worldID dereferences that owner.
            var world = Main.ActiveWorldFileData;
            return new WorldTileSource(Main.tile,Main.netMode==1?Main.sectionManager:null,client,client?.Socket,world,Main.maxTilesX,Main.maxTilesY,Main.netMode,world?.WorldId ?? 0,world?.UniqueId ?? Guid.Empty);
        }
        internal bool Current
        {
            get
            {
                var activeWorld = Main.ActiveWorldFileData;
                return activeWorld != null && tiles != null && ReferenceEquals(tiles, Main.tile) && width == Main.maxTilesX && height == Main.maxTilesY &&
                    mode == Main.netMode && ReferenceEquals(world, activeWorld) && worldId == activeWorld.WorldId && uniqueId == activeWorld.UniqueId &&
                    (mode != 1 || ReferenceEquals(sections, Main.sectionManager) && ReferenceEquals(connection, Netplay.Connection) && ReferenceEquals(socket, Netplay.Connection?.Socket));
            }
        }
    }
}
