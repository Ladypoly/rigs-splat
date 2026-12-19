using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RigsV6.Editor
{
    // Keeps the players of the open scene streaming outside play mode, and repaints the views until the picture is complete.
    [InitializeOnLoad]
    internal static class ScenePreview
    {
        const int Rest=60;       // steps without any change before the repaints stop
        const double Longest=20; // seconds after the last real change, because a scan may swap levels forever
        static int quiet,state,pages;
        static double moved;
        static Vector3 eye;
        static Quaternion look;
        static ScenePreview(){
            RigsPlayer.Hides=Hidden;
            // Automated runs open players themselves. Nobody looks at a Scene view there.
            if(!Application.isBatchMode)EditorApplication.update+=Step;
        }
        internal static bool Hidden(RigsPlayer player,Camera camera)=>
            !StageUtility.IsGameObjectRenderedByCamera(player.gameObject,camera)||
            camera.cameraType==CameraType.SceneView&&SceneVisibilityManager.instance.IsHidden(player.gameObject);
        // The Scene view in front, or null when every Scene view is behind another tab.
        static SceneView Front(){
            var last=SceneView.lastActiveSceneView;
            if(last&&last.hasFocus)return last;
            foreach(SceneView view in SceneView.sceneViews)if(view&&view.hasFocus)return view;
            return null;
        }
        // What the user changed, and clips that opened.
        static int State(List<RigsPlayer> players){
            var hash=new HashCode();
            foreach(var p in players){
                hash.Add(p.Ready);hash.Add(p.Frame);hash.Add(p.gpu?.Layered);
                hash.Add(p.Quality);hash.Add(p.VisibleBudget);hash.Add(p.DetailPriority);hash.Add(p.Importance);
                hash.Add(p.transform.localToWorldMatrix);
            }
            return hash.ToHashCode();
        }
        // Detail that is still arriving or fading.
        static int Pages(List<RigsPlayer> players){
            var hash=new HashCode();
            foreach(var p in players){
                hash.Add(p.ResidentPages);
                var s=p.gpu?.clip.spatial;
                if(s!=null){hash.Add(s.TierBudget);hash.Add(s.Switches);hash.Add(s.Selected);hash.Add(s.Missing);}
            }
            return hash.ToHashCode();
        }
        static void Step(){
            var players=RigsPlayer.Edited;
            if(players.Count==0){RigsPlayer.Lead=null;return;}
            if(BuildPipeline.isBuildingPlayer||EditorApplication.isCompiling||
                EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isPlaying)return;
            var view=Front();
            RigsPlayer.Lead=view?view.camera:null;
            for(int i=players.Count-1;i>=0;i--)players[i].EditStep();
            double now=EditorApplication.timeSinceStartup;
            if(view&&view.camera){
                var at=view.camera.transform;
                if(at.position!=eye||at.rotation!=look){eye=at.position;look=at.rotation;quiet=0;moved=now;}
            }
            int next=State(players);
            if(next!=state){state=next;quiet=0;moved=now;}
            next=Pages(players);
            if(next!=pages){pages=next;quiet=0;}
            if(quiet>=Rest||now-moved>Longest)return;
            quiet++;
            SceneView.RepaintAll();
            EditorApplication.QueuePlayerLoopUpdate(); // the Game view
        }
    }
}
