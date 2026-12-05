using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
namespace StudyLeaf {
 public class Chapter {public string Id,Title,At,LastProcessed,ArchivedAt;public bool Manual,DirectoryPinned,DirectoryArchived;}
 public class ChapterAssignment {public string EvidenceId,ChapterId,NewTitle,Decision,Confidence;}
 public class ChapterAssignmentBatch {public List<ChapterAssignment> Items;}
 public static class ChapterBook {
  public const string LegacyId="legacy-notes";
  static string Clean(string s){return Regex.Replace((s??"").Normalize(NormalizationForm.FormKC),@"[\p{P}\p{Z}\s]","").ToLowerInvariant();}
  public static Chapter Existing(Lesson l,string id){return l==null||String.IsNullOrEmpty(id)?null:l.Chapters.FirstOrDefault(x=>x.Id==id);}
  public static bool IsArchivedChapter(Lesson l,string id){var ch=Existing(l,id);return ch!=null&&ch.DirectoryArchived;}
  public static Chapter ActiveChapter(Lesson l,string id){var ch=Existing(l,id);return ch!=null&&!ch.DirectoryArchived?ch:null;}
  public static string ResolveCaptureChapter(Lesson l,string selectedChapterId,bool pendingView){
   if(l==null||pendingView)return null;
   var ch=ActiveChapter(l,selectedChapterId);
   return ch==null?null:ch.Id;
  }
  public static string CaptureLocation(Lesson l,string chapterId){
   if(l==null)return "当前课程";
   var ch=ActiveChapter(l,chapterId);
   return ch==null?l.Title:l.Title+" / "+ch.Title;
  }
  public static Evidence LatestImage(Lesson l){
   if(l==null||l.Evidence==null)return null;
   return l.Evidence.LastOrDefault(e=>e!=null&&!e.InboxDeleted&&!e.ReferenceOnly&&Store.Visual(e.File)&&!IsArchivedChapter(l,e.ChapterId));
  }
  public static bool Migrate(Lesson l){
   if(l.Chapters==null)l.Chapters=new List<Chapter>();
   var missing=l.Cards.Where(c=>Existing(l,c.ChapterId)==null).ToArray();
   if(missing.Length==0)return false;
   var old=Existing(l,LegacyId);
   if(old==null){old=new Chapter{Id=LegacyId,Title="已有笔记",At=l.At,Manual=true};l.Chapters.Insert(0,old);}
   foreach(var c in missing){c.ChapterId=old.Id;foreach(string source in c.Sources??new string[0]){
    var e=l.Evidence.FirstOrDefault(x=>x.Id==source);
    if(e!=null&&String.IsNullOrEmpty(e.ChapterId))e.ChapterId=old.Id;
   }}
   if(old.LastProcessed==null)old.LastProcessed=Engine.Fingerprint(View(l,old));
   return true;
  }
  public static Chapter Create(Lesson l,string title,bool manual){
   string cleaned=(title??"").Trim();
   if(cleaned.Length<2||cleaned.Length>60||Clean(cleaned).Length<2)throw new ArgumentException("章节名称应是 2–60 个字符。");
   var old=l.Chapters.FirstOrDefault(c=>Clean(c.Title)==Clean(cleaned));
   if(old!=null)return old;
   var cnew=new Chapter{Id=Store.Id(),Title=cleaned,At=Store.Now(),Manual=manual};
   l.Chapters.Add(cnew);return cnew;
  }
  public static bool Pin(Lesson l,string id){
   if(String.IsNullOrEmpty(id)){l.CaptureChapterId=null;return true;}
   var chapter=Existing(l,id);if(chapter==null||chapter.DirectoryArchived)return false;
   l.CaptureChapterId=id;return true;
  }
  public static bool Assign(Lesson l,Evidence e,string chapterId,bool manual){
   var c=Existing(l,chapterId);
   if(e==null||c==null||c.DirectoryArchived||!l.Evidence.Contains(e))return false;
   if(!manual&&(!String.IsNullOrEmpty(e.ChapterId)||e.ManualChapter))return false;
   var previous=Existing(l,e.ChapterId);
   if(previous!=null&&previous.Id!=c.Id)previous.LastProcessed=null;
   e.ChapterId=c.Id;e.ManualChapter=manual;e.RoutingPending=false;c.LastProcessed=null;
   return true;
  }
  public static List<Evidence> Pending(Lesson l,bool manual){
   return l.Evidence.Where(e=>StudyRequests.Text(e)==null&&!e.InboxDeleted&&!String.IsNullOrWhiteSpace(e.Text)&&String.IsNullOrEmpty(e.ChapterId)&&!e.ManualChapter&&(manual||!e.RoutingPending)).Take(12).ToList();
  }
  public static int Apply(Lesson l,IEnumerable<ChapterAssignment> items,IEnumerable<string> allowed){
   var idset=new HashSet<string>(allowed);var changed=0;
   var seen=new HashSet<string>();
   foreach(var pick in items??new ChapterAssignment[0]){
    if(pick==null||String.IsNullOrEmpty(pick.EvidenceId)||!idset.Contains(pick.EvidenceId)||!seen.Add(pick.EvidenceId))continue;
    var e=l.Evidence.FirstOrDefault(x=>x.Id==pick.EvidenceId);
    if(e==null||e.InboxDeleted||e.ManualChapter||!String.IsNullOrEmpty(e.ChapterId))continue;
    Chapter chosen=null;
    if(pick.Confidence=="high"&&pick.Decision=="existing")chosen=Existing(l,pick.ChapterId);
    if(pick.Confidence=="high"&&pick.Decision=="new"&&!String.IsNullOrWhiteSpace(pick.NewTitle)){
     string title=pick.NewTitle.Trim();
     if(title.Length>=2&&title.Length<=60&&Clean(title).Length>=2)chosen=Create(l,title,false);
    }
    if(chosen!=null&&Assign(l,e,chosen.Id,false))changed++;
    else e.RoutingPending=true;
   }
   foreach(var e in l.Evidence.Where(e=>idset.Contains(e.Id)&&!seen.Contains(e.Id)&&String.IsNullOrEmpty(e.ChapterId)&&!e.ManualChapter)){e.RoutingPending=true;}
   return changed;
  }
  public static bool SetInboxDeleted(Lesson l,Evidence e,bool deleted){
   if(e==null||!l.Evidence.Contains(e)||e.InboxDeleted==deleted)return false;
   var ch=Existing(l,e.ChapterId);
   var wasClean=ch!=null&&ch.LastProcessed==Engine.Fingerprint(View(l,ch));
   e.InboxDeleted=deleted;
   if(wasClean&&deleted)ch.LastProcessed=Engine.Fingerprint(View(l,ch));
   if(!deleted){e.RoutingPending=false;if(ch!=null)ch.LastProcessed=null;}
   return true;
  }
  public static bool SafeSources(Lesson course,Chapter chapter,Card change,Card prior){
   var history=new HashSet<string>(prior==null?new string[0]:prior.Sources??new string[0]);
   return (change.Sources??new string[0]).All(id=>course.Evidence.Any(e=>e.Id==id&&(e.ChapterId==chapter.Id||history.Contains(id))));
  }
  public static void CarryHistoricalFigures(Lesson course,Chapter chapter,Card change,Card prior){
   if(prior==null)return;
   var keep=(prior.Figures??new Figure[0]).Where(f=>f!=null&&course.Evidence.Any(e=>e.Id==f.SourceId&&e.ChapterId!=chapter.Id));
   var current=change.Figures??new Figure[0];
   change.Figures=current.Concat(keep.Where(old=>!current.Any(f=>f!=null&&f.SourceId==old.SourceId))).ToArray();
  }
  public static Lesson View(Lesson lesson,Chapter chapter,bool keepLinked=false){
   var own=lesson.Cards.Where(c=>c.ChapterId==chapter.Id).ToList();
   var linked=keepLinked?new HashSet<string>(own.SelectMany(c=>c.Sources??new string[0])):new HashSet<string>();
   return new Lesson{Id=lesson.Id,Title=lesson.Title+" / "+chapter.Title,At=lesson.At,LastProcessed=chapter.LastProcessed,Revision=lesson.Revision,
    Evidence=lesson.Evidence.Where(e=>(!e.InboxDeleted&&e.ChapterId==chapter.Id)||linked.Contains(e.Id)).ToList(),Cards=own};
  }
 }
}




