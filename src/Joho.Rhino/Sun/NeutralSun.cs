#nullable disable
using System;
using System.Collections.Generic;
using System.Drawing;
using Rhino;
using Rhino.Geometry;
namespace Joho.Sun {
    // A temporary white directional light uses Rhino's calculated sun direction.
    // Rhino's built-in sun always varies its colour with altitude.
    internal sealed class NeutralSun : IDisposable {
        readonly RhinoDoc doc;
        readonly bool enabled;
        readonly Dictionary<Guid,Light> saved = new Dictionary<Guid,Light>();
        Guid id;
        Point3d center;
        double radius;
        bool disposed;
        readonly Eto.Forms.UITimer watch = new Eto.Forms.UITimer();
        Vector3d lastDirection;
        double dayIntensity=1;
        bool lastAboveHorizon;
        public NeutralSun(RhinoDoc document) {
            doc=document;enabled=doc.Lights.Sun.Enabled;
            try {
                var bounds=BoundingBox.Empty;
                foreach(var obj in doc.Objects)
                    if(!obj.IsDeleted && !obj.IsHidden && doc.Layers[obj.Attributes.LayerIndex].IsVisible)
                        bounds.Union(obj.Geometry.GetBoundingBox(true));
                center=bounds.IsValid?bounds.Center:doc.Views.ActiveView.ActiveViewport.CameraTarget;
                radius=bounds.IsValid?Math.Max(1,bounds.Diagonal.Length):1000;
                foreach(var item in doc.Lights) {
                    if(item.IsDeleted || !item.LightGeometry.IsEnabled)continue;
                    var light=item.LightGeometry.Duplicate() as Light;
                    saved.Add(item.Id,light);
                    var off=light.Duplicate() as Light;off.IsEnabled=false;doc.Lights.Modify(item.Id,off);off.Dispose();
                }
                int index;
                using(var source=doc.Lights.Sun.Light)
                using(var sun=new Light {LightStyle=LightStyle.WorldDirectional,Diffuse=Color.White,Specular=Color.Black,IsEnabled=true,ShadowIntensity=1,Direction=source.Direction,Intensity=1,Name="JOHO Sun temporary sunlight"})
                    index=doc.Lights.Add(sun);
                if(index<0)throw new InvalidOperationException("Cannot create neutral sunlight.");
                id=doc.Lights[index].Id;
                watch.Interval=.15;
                watch.Elapsed+=WatchSun;
                watch.Start();
            } catch {Dispose();throw;}
        }
        public void Update(double intensity) {
            if(disposed)return;
            dayIntensity=intensity;
            var sun=doc.Lights.Sun;
            Vector3d direction;
            using(var source=sun.Light)direction=source.Direction;
            direction.Unitize();bool aboveHorizon=sun.Altitude>0;
            using(var light=new Light {LightStyle=LightStyle.WorldDirectional,Diffuse=Color.White,Specular=Color.Black,IsEnabled=true,ShadowIntensity=1,Intensity=aboveHorizon?intensity:0,Name="JOHO Sun temporary sunlight",Location=center-direction*(radius*2),Direction=direction*radius}) {
                if(!doc.Lights.Modify(id,light))throw new InvalidOperationException("JOHO Sun light was removed. Stop and restart preview.");
            }
            sun.Enabled=false;lastDirection=direction;lastAboveHorizon=aboveHorizon;
        }
        void WatchSun(object sender,EventArgs args) {
            // 타이머에서 빠져나간 예외는 Rhino(Mac)를 끝낸다. 읽는 것까지 모두 안에 둔다.
            try {
            if(disposed || RhinoDoc.FromRuntimeSerialNumber(doc.RuntimeSerialNumber)==null)return;
            var sun=doc.Lights.Sun;var direction=sun.Vector;direction.Unitize();
            // Also follow edits in Rhino's Sun panel while playback is paused.
            if((direction-lastDirection).Length<1e-10 && (sun.Altitude>0)==lastAboveHorizon && !sun.Enabled)return;
            Update(dayIntensity);doc.Views.Redraw();}
            catch(Exception error){watch.Stop();RhinoApp.WriteLine(error.Message);}
        }
        public void Dispose() {
            if(disposed)return;disposed=true;
            watch.Stop();watch.Dispose();
            foreach(var item in doc.Lights)if(item.Id==id){doc.Lights.Delete(item);break;}
            foreach(var item in saved){doc.Lights.Modify(item.Key,item.Value);item.Value.Dispose();}
            doc.Lights.Sun.Enabled=enabled;
        }
    }
}
