using System;

namespace JueMingR.Features.Combat
{
    // Display switches are deliberately independent of attack automation and
    // of each other. Radius zero tests the real mouse point against hitboxes;
    // it neither disables the display nor means an unlimited search.
    public sealed class ObservationOptions
    {
        public bool Collision {get;}
        public bool Path {get;}
        public bool ClearLine {get;}
        public bool MouseCenter {get;}
        public bool Critters {get;}
        public bool Dummy {get;}
        public bool Marker {get;}
        public bool Aim {get;}
        // This permits the gameplay shortcut. The pinned NPC is session state
        // owned by the host, never a preference or a result of Toggle(7).
        public bool AimLock {get;}
        public int Radius {get;}
        // Field identities belong to the preference, not the order of rows or
        // hotkeys. Field 2 is already the aiming policy.
        public const int ExplosionRangeField = 9, ExplosionTerrainField = 10, ExplosionDamageField = 11;
        public bool ExplosionRange {get;}
        public bool ExplosionTerrain {get;}
        public bool ExplosionDamage {get;}
        public ObservationOptions(bool collision,bool path,bool clearLine,bool mouseCenter,bool dummy,int radius)
            :this(collision,path,clearLine,mouseCenter,dummy,radius,false){}
        public ObservationOptions(bool collision=false,bool path=false,bool clearLine=false,bool mouseCenter=false,bool dummy=false,int radius=25,bool marker=false)
            :this(collision,path,clearLine,mouseCenter,dummy,radius,marker,false){}
        public ObservationOptions(bool collision,bool path,bool clearLine,bool mouseCenter,bool dummy,int radius,bool marker,bool aim)
            :this(collision,path,clearLine,mouseCenter,dummy,radius,marker,aim,false){}
        public ObservationOptions(bool collision,bool path,bool clearLine,bool mouseCenter,bool dummy,int radius,bool marker,bool aim,bool aimLock)
            :this(collision,path,clearLine,mouseCenter,dummy,radius,marker,aim,aimLock,false){}
        public ObservationOptions(bool collision,bool path,bool clearLine,bool mouseCenter,bool dummy,int radius,bool marker,bool aim,bool aimLock,bool critters)
            :this(collision,path,clearLine,mouseCenter,dummy,radius,marker,aim,aimLock,critters,false,true,true){}
        public ObservationOptions(bool collision,bool path,bool clearLine,bool mouseCenter,bool dummy,int radius,bool marker,bool aim,bool aimLock,bool critters,
            bool explosionRange,bool explosionTerrain,bool explosionDamage)
        {
            if(radius<0 || radius>50)throw new ArgumentOutOfRangeException(nameof(radius));
            Collision=collision;Path=path;ClearLine=clearLine;MouseCenter=mouseCenter;Dummy=dummy;Radius=radius;Marker=marker;Aim=aim;AimLock=aimLock;Critters=critters;
            ExplosionRange=explosionRange;ExplosionTerrain=explosionTerrain;ExplosionDamage=explosionDamage;
        }
        public bool IsEnabled(int field)
        {
            switch(field)
            {
                case 0:return Collision;
                case 1:return Path;
                case 2:return ClearLine;
                case 3:return MouseCenter;
                case 4:return Dummy;
                case 5:return Marker;
                case 6:return Aim;
                case 7:return AimLock;
                case 8:return Critters;
                case ExplosionRangeField:return ExplosionRange;
                case ExplosionTerrainField:return ExplosionTerrain;
                case ExplosionDamageField:return ExplosionDamage;
                default:throw new ArgumentOutOfRangeException(nameof(field));
            }
        }
        public ObservationOptions Toggle(int field)
        {
            if(field<0 || field>ExplosionDamageField)throw new ArgumentOutOfRangeException(nameof(field));
            return new ObservationOptions(Collision^(field==0),Path^(field==1),ClearLine^(field==2),MouseCenter^(field==3),Dummy^(field==4),Radius,Marker^(field==5),Aim^(field==6),AimLock^(field==7),Critters^(field==8),
                ExplosionRange^(field==ExplosionRangeField),ExplosionTerrain^(field==ExplosionTerrainField),ExplosionDamage^(field==ExplosionDamageField));
        }
        public ObservationOptions WithRadius(int value){return new ObservationOptions(Collision,Path,ClearLine,MouseCenter,Dummy,value,Marker,Aim,AimLock,Critters,ExplosionRange,ExplosionTerrain,ExplosionDamage);}
    }
}
