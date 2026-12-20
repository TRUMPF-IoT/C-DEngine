// SPDX-FileCopyrightText: Copyright (c) 2009-2020 TRUMPF Laser GmbH, authors: C-Labs
//
// SPDX-License-Identifier: MPL-2.0

using nsCDEngine.Engines;
using nsCDEngine.Engines.ThingService;
using nsCDEngine.Security;
using nsCDEngine.ViewModels;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace nsCDEngine.BaseClasses
{
    public static partial class TheCommonUtils
    {
        private static readonly string[] holoDevices = new string[] { "hololens", "holographic", "edge/14.14342", "edge/14.14393" };
        private static readonly string[] botDevices = new string[] { "prometheus" };
        private static readonly string[] mobileDevices = new string[] {"iphone","ppc", "iPad",
                                                      "windows ce","blackberry",
                                                      "opera mini","mobile","palm",
                                                      "portable","opera mobi" };

        internal static bool cdeDeleteIfContainsCookie(List<string> pCookies, string pCook)
        {
            for (int i = 0; i < pCookies.Count; i++)
            {
                string[] tco = pCookies[i].Split(';');
                if (tco[0] == pCook)
                {
                    pCookies.Remove(pCookies[i]);
                    return true;
                }
            }
            return false;
        }

        internal static string cdeSQLEncode(object oStr)
        {
            if (oStr == null) return "";
            string iStr = CStr(oStr);
            if (iStr.Length == 0) return "";
            //<New>CM,3.5.200,3/12/2004,SQLEncode will not allow the SQL Remarks syntax anymore
            int pos = iStr.IndexOf("'", 0);
            if (pos >= 0 && iStr.IndexOf("--", pos) >= 0)
                iStr = iStr.Substring(0, pos);
            //</New>
            return iStr.Replace("'", "''"); 
        }

        #region internal Get... functions
        internal static string GetMyDevicesSQLFilter()
        {
            string res = "";
            if (TheBaseAssets.MyServiceHostInfo.MyDeviceInfo != null)
                res += "DeviceID='" + TheBaseAssets.MyServiceHostInfo.MyDeviceInfo.DeviceID + "'";
            foreach (TheDeviceRegistryData tstre in TheBaseAssets.MyApplication.MyUserManager.GetMyDevices())
            {
                if (tstre.DeviceID.Equals(TheBaseAssets.MyServiceHostInfo.MyDeviceInfo.DeviceID)) continue;
                if (res.Length > 0) res += " or ";
                res += "DeviceID='" + tstre.DeviceID + "'";
            }
            if (res.Length > 0) res = "(" + res + ")";
            return res;
        }

        internal static TheClientInfo GetClientInfo(TheProcessMessage pMsg)
        {
            TheClientInfo tRes = new ()
            {
                UserID = pMsg.CurrentUserID,
                NodeID = pMsg.Message.GetOriginator(),
                IsFirstNode = pMsg.Message.IsFirstNode()
            };
            tRes.IsOnCloud = (tRes.IsFirstNode && TheBaseAssets.MyServiceHostInfo.IsCloudService) || !tRes.IsFirstNode;
            tRes.IsTrusted = TheBaseAssets.MySettings.IsNodeTrusted(pMsg.Message.GetOriginatorSecurityProxy());
            if (!tRes.IsTrusted && pMsg.Message.HobCount() == 3 && TheBaseAssets.MyServiceHostInfo.IsIsolated)
                tRes.IsTrusted = TheBaseAssets.MySettings.IsNodeTrusted(pMsg.Message.GetLastRelay());
            tRes.IsUserTrusted = TheUserManager.IsUserTrusted(pMsg.CurrentUserID);
            TheSessionState tSess = TheBaseAssets.MySession.ValidateSEID(TheCommonUtils.CGuid(pMsg.Message.SEID));  //HIGH NMI frequency
            if (tSess != null)
            {
                tRes.LCID = TheCommonUtils.GetLCID(pMsg); 
                tRes.WebPlatform = tSess.WebPlatform;
                tRes.IsMobile = (tSess.WebPlatform == eWebPlatform.Mobile);
            }
            return tRes;
        }

        internal static cdeSenderType GetOriginST(TheChannelInfo pChan)
        {
            if (pChan == null)
                return cdeSenderType.NOTSET;
            return pChan.SenderType == cdeSenderType.CDE_CUSTOMISB ? pChan.SenderType : TheBaseAssets.MyServiceHostInfo.MyDeviceInfo.SenderType;
        }

        internal static Guid GetDeviceIDFromTopic(string pTopic)
        {
            Guid DeviceID = Guid.Empty;
            string[] tt = pTopic.Split(';');
            if (tt.Length > 1) DeviceID = CGuid(tt[1]);
            return DeviceID;
        }

        internal static int GetLCID(TheProcessMessage pMSG, TheSessionState session)
        {
            int lcid = 0;
            if (session != null)
            {
                lcid = session.LCID;
            }
            if (lcid == 0)
            {
                var user = pMSG != null ? TheUserManager.GetUserByID(pMSG.CurrentUserID) : null;
                if (user != null)
                {
                    lcid = user.LCID;
                }
                if (lcid == 0)
                {
                    lcid = TheBaseAssets.MyServiceHostInfo.DefaultLCID;
                }
            }
            return lcid;
        }

        internal static string GetCustomClassType(out Type pType, string pClassName)
        {
            string tError = "";
            pType = null;
            try
            {
                List<Type> Typelist = TheCommonUtils.cdeGetExecutingAssembly().GetTypes().Where(tt => tt.FullName.EndsWith(pClassName)).ToList();
                if (Typelist?.Count == 0)
                {
                    Typelist = Assembly.GetCallingAssembly().GetTypes().Where(tt => tt.FullName.EndsWith(pClassName)).ToList();
                    if (Typelist?.Count == 0)
                        Typelist = TheBaseAssets.MyServiceTypes.Where(tt => tt.FullName.EndsWith(pClassName)).ToList();
                }
                if (Typelist != null && Typelist.Count > 0)
                    pType = Typelist[0];
                if (pType == null)
                    tError = "Could not find: " + pClassName;
            }
            catch (Exception e)
            {
                tError = "GetCustomClassType Fatal Error:" + e.ToString();
            }
            return tError;
        }
        #endregion

        internal static bool SetPropValue(object target, string propName, object value)
        {
            bool success = true;
            try
            {
                PropertyInfo tInfo = target.GetType().GetProperty(propName);
                if (tInfo != null)
                {
                    var targetValue = Convert.ChangeType(value, tInfo.PropertyType);
                    tInfo.SetValue(target, targetValue, BindingFlags.SetProperty | BindingFlags.Public, null, null, null);
                }
                else
                {
                    FieldInfo tF = target.GetType().GetField(propName);
                    if (tF != null)
                    {
                        tF.SetValue(target, value);
                    }
                    else
                    {
                        success = false;
                    }
                }
            }
            catch
            {
                success = false;
            }
            return success;
        }

        #region internal probes
        internal static bool IsPropertyOfClass(string propName, Type nmiPlatBag)
        {
            PropertyInfo[] tInfo = nmiPlatBag.GetProperties(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance);
            return tInfo.Any(s => s.Name == propName);
        }

        internal static bool Check4ValidEmail(string userName)
        {
            if (string.IsNullOrEmpty(userName))
            {
                return false;
            }
            if (!userName.Contains("@") || !userName.Contains(".") || userName.Length < 5)
            {
                return false;
            }
            // TODO Do RegEx validation (like in NMI/.TS)
            //var RegExp = new RegexStringValidator("[a-z0-9!#$%&'*+\\=?^_`{|}~-]+(?:\\.[a-z0-9!#$%&'*+\\=?^_`{|}~-]+)*@(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\\.)+[a-z0-9](?:[a-z0-9-]*[a-z0-9])?")
            ////var filter:RegExp = /^([a-zA-Z0-9_\.\-])+\@(([a-zA-Z0-9\-])+\.)+([a-zA-Z0-9]{2,4})+$/
            ////var filter:RegExp = /[a-z0-9!#$%&'*+/=?^_`{|}~-]+(?:\.[a-z0-9!#$%&'*+/=?^_`{|}~-]+)*@(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+(?:[A-Z]{2}|com|org|net|gov|biz|info|name|aero|biz|info|jobs|museum)/
            // !email || !filter.test(email.toLowerCase()) || email.substring(0, 1) === '.' || email.substring(email.length - 1, 1) === '.'
            //    return false
            return true;
        }
        #endregion

        #region internal converter and creater
        internal static string CTypeToString(Type fType, object orgValue)
        {
            if (fType.Equals(typeof(DateTime)))
            {
                if (((DateTime)orgValue).Equals(DateTime.MinValue))
                    orgValue = null;
                else
                {
                    DateTimeOffset tDateTime = CDate(orgValue);
                    orgValue = string.Format("{0:MM/dd/yyyy hh:mm:ss.fff tt zzz}", tDateTime); // CODE REVIEW: Why this format, specifically AM/PM? Display in JS/NMI? CM: This is for SQL Server. If it can handle ISO format we should switch to ISO
                }
            }
            else if (fType.Equals(typeof(DateTimeOffset)))
            {
                if (((DateTimeOffset)orgValue).Equals(DateTimeOffset.MinValue))
                    orgValue = null;
                else
                {
                    DateTimeOffset tDateTime = (DateTimeOffset)orgValue;
                    orgValue = string.Format("{0:MM/dd/yyyy hh:mm:ss.fff tt zzz}", tDateTime); // CODE REVIEW: Why this format, specifically AM/PM? Display in JS/NMI? CM: This is for SQL Server. If it can handle ISO format we should switch to ISO
                }
            }
            else
            {
                if (fType.IsEnum)
                    orgValue = (int)orgValue;
            }
            if (orgValue == null)
                return "";
            else
                return orgValue.ToString();
        }

        internal static string CreateListFromDataSource(string pDataSource)
        {
            if (string.IsNullOrEmpty(pDataSource)) return null;

            string[] t = pDataSource.Split(new string[] { ";:;" }, StringSplitOptions.None);
            GetCustomClassType(out Type TemplateType, t[0]);

            if (TemplateType == null) return null;
            object tres = Activator.CreateInstance(TemplateType);
            return SerializeObjectToJSONString(tres);
        }

        internal static void GuidSwitchNetworkOrder(byte[] guidBytes)
        {
            SwitchBytes(guidBytes, 0, 3);
            SwitchBytes(guidBytes, 1, 2);
            SwitchBytes(guidBytes, 4, 5);
            SwitchBytes(guidBytes, 6, 7);
        }

        internal static void SwitchBytes(byte[] bytes, int i, int j)
        {
            (bytes[j], bytes[i]) = (bytes[i], bytes[j]);
        }

        internal static string MOTLockGenerator()
        {
            string ret = "";
            string last = "";
            uint plen = cdeRND.NextUInt(4, 8);
            int eTries = 0;
            for (int i = 0; i < plen; i++)
            {
                string pnew = cdeRND.NextUInt(0, 999).ToString();
                if (!last.Equals(pnew))
                {
                    if (ret.Length > 0) ret += ";";
                    ret += pnew;
                    last = pnew;
                }
                else
                {
                    if (eTries < plen)
                    {
                        i--;
                        eTries++;
                    }
                }
            }
            return ret;
        }
        #endregion

        internal static bool ProcessChunkedMessage(string[] CommandParts, TSM recvMessage)
        {
            if (recvMessage.PLB == null)
            {
                TheBaseAssets.MySYSLOG.WriteToLog(286, new TSM("CoreComm", string.Format("Chunk Error: PLB must not be null {0}-{1} - {2} - TXT:{3}", CommandParts[2], CommandParts[3], CommandParts[1], recvMessage.TXT), eMsgLevel.l1_Error));
                return false;
            }

            Guid chunkGuid = TheCommonUtils.CGuid(CommandParts[3]);
            if (chunkGuid != Guid.Empty)
            {
                var chunkIndex = int.Parse(CommandParts[1]);
                var expectedChunkCount = TheCommonUtils.CInt(CommandParts[2]);
                try
                {
                    TheReceivedParts tDic = null;
                    bool bNewlyAdded = false;
                    bool bComplete = false;
                    int pendingTSMCount = 0;
                    TheBaseAssets.MyReceivedParts.MyRecordsRWLock.RunUnderUpgradeableReadLock(() =>
                    {
                        tDic = TheBaseAssets.MyReceivedParts.GetEntryByID(chunkGuid);
                        if (tDic == null)
                        {
                            bNewlyAdded = true;
                            tDic = new TheReceivedParts()
                            {
                                MyParts = new cdeConcurrentDictionary<int, byte[]>()         //DIC-Allowed
                            };
                            tDic.MyParts.TryAdd(chunkIndex, recvMessage.PLB);
                            tDic.cdeMID = chunkGuid;
                            TheBaseAssets.MyReceivedParts.AddAnItem(tDic, null);
                        }
                        else
                        {
                            // TODO: need to expire incomplete TSMs.
                            tDic.MyParts.TryAdd(chunkIndex, recvMessage.PLB);
                        }
                        if (tDic.MyParts.Count == expectedChunkCount) // CODE REVIEW: This allows single-chunk TSMs. Previously those would be ignored (leaked in MyReceivedParts). Should we drop or allow?
                        {
                            TheBaseAssets.MyReceivedParts.RemoveAnItem(tDic, null);
                            bComplete = true;
                        }
                        else if (!bNewlyAdded)
                        {
                            TheBaseAssets.MyReceivedParts.AddOrUpdateItem(tDic);
                        }
                        pendingTSMCount = TheBaseAssets.MyReceivedParts.Count;
                    });
                    if (tDic != null)
                    {
                        if (bComplete)
                        {
                            int cntFinal = 0;
                            for (int i = 0; i < tDic.MyParts.Count; i++) cntFinal += tDic.MyParts[i].Length;
                            recvMessage.PLB = new byte[cntFinal];
                            int bufPos = 0;
                            for (int i = 0; i < tDic.MyParts.Count; i++)
                            {
                                TheCommonUtils.cdeBlockCopy(tDic.MyParts[i], 0, recvMessage.PLB, bufPos, tDic.MyParts[i].Length);
                                bufPos += tDic.MyParts[i].Length;
                            }
                            TheBaseAssets.MySYSLOG.WriteToLog(286, TSM.L(eDEBUG_LEVELS.ESSENTIALS) ? null : new TSM("CoreComm", $"MultiNode Package Completed ! {tDic.MyParts.Count}/{chunkIndex}-{expectedChunkCount} - {recvMessage.PLB.Length} - ID:{chunkGuid} Pending:{pendingTSMCount} TXT:{recvMessage.TXT}", eMsgLevel.l7_HostDebugMessage));
                            tDic.MyParts = null;
                            tDic = null;
                        }
                        else
                        {
                            IBaseEngine tBase = TheThingRegistry.GetBaseEngine(recvMessage.ENG);
                            tBase?.FireEvent(eEngineEvents.ChunkReceived, $"{tDic.MyParts.Count},{chunkIndex},{recvMessage.TXT}", true); // CODE REVIEW: Should we fire this event also for the last chunk received? Technically a breaking change
                            if (bNewlyAdded)
                            {
                                TheBaseAssets.MySYSLOG.WriteToLog(286, TSM.L(eDEBUG_LEVELS.ESSENTIALS) ? null : new TSM("CoreComm", $"New MultiNode Started {tDic.MyParts.Count}/{chunkIndex}-{expectedChunkCount} - {recvMessage.PLB.Length} - ID:{chunkGuid} Pending:{pendingTSMCount}TXT:{recvMessage.TXT}", eMsgLevel.l7_HostDebugMessage));
                            }
                            else
                            {
                                TheBaseAssets.MySYSLOG.WriteToLog(286, TSM.L(eDEBUG_LEVELS.ESSENTIALS) ? null : new TSM("CoreComm", $"MultiNode received {tDic.MyParts.Count}/{chunkIndex}-{expectedChunkCount} - {recvMessage.PLB.Length} - ID:{chunkGuid} Pending:{pendingTSMCount} TXT:{recvMessage.TXT}", eMsgLevel.l7_HostDebugMessage));
                            }
                            return false;
                        }
                    }
                    else
                    {
                        TheBaseAssets.MySYSLOG.WriteToLog(286, TSM.L(eDEBUG_LEVELS.ESSENTIALS) ? null : new TSM("CoreComm", $"Internal error processing MultiNode unknown/{chunkIndex}-{expectedChunkCount} - {recvMessage.PLB.Length} - ID:{chunkGuid} Pending:{pendingTSMCount} TXT:{recvMessage.TXT}", eMsgLevel.l1_Error));
                        return false;
                    }
                }
                catch (Exception e)
                {
                    TheBaseAssets.MySYSLOG.WriteToLog(286, TSM.L(eDEBUG_LEVELS.OFF) ? null : new TSM("CoreComm", string.Format("Chunking error - ID:{0}", e.ToString()), eMsgLevel.l7_HostDebugMessage));
                }
            }
            return true;
        }


        #region Internal Assembly functions
        internal static string GetAssemblyResourceStr(Assembly a, string pName)
        {
            if (a == null)
                a = cdeGetExecutingAssembly();
            Stream astreamjs = a.GetManifestResourceStream(pName);
            if (astreamjs == null)
            {
                string[] t = a.GetManifestResourceNames();
                for (int i = 0; i < t.Length; i++)
                {
                    if (t[i].EndsWith("." + pName, StringComparison.OrdinalIgnoreCase))
                    {
                        astreamjs = a.GetManifestResourceStream(t[i]);
                        break;
                    }
                }
            }
            if (astreamjs != null)
            {
                using (StreamReader tStrjs = new (astreamjs))
                {
                    return tStrjs.ReadToEnd();
                }
            }
            return null;
        }

        internal static Assembly cdeGetExecutingAssembly()
        {
            return Assembly.GetExecutingAssembly();
        }

        internal static byte[] GetAssemblyResource(Assembly a, string pName)
        {
            if (a == null)
            {
                a = cdeGetExecutingAssembly();
            }
            string[] t = a.GetManifestResourceNames();
            pName = pName.Replace('/', '.').Replace('\\', '.');
            pName = (pName.StartsWith(".") ? "" : ".")+pName;
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i].EndsWith(pName, StringComparison.OrdinalIgnoreCase))
                {
                    Stream imgStream = a.GetManifestResourceStream(t[i]);
                    if (imgStream != null)
                    {
                        using (MemoryStream ms = new ())
                        {
                            imgStream.CopyTo(ms);
                            return ms.ToArray();
                        }
                    }
                }
            }
            return null;
        }

        internal static string GetAssemblyProduct(object plugin)
        {
            return GetAssemblyAttribute<System.Reflection.AssemblyProductAttribute>(plugin)?.Product;
        }

        private static T GetAssemblyAttribute<T>(object plugin) where T : class
        {
            T attribute = null;
            try
            {
                Type pluginType;
                if (plugin is Type)
                {
                    pluginType = plugin as Type;
                }
                else
                {
                    pluginType = plugin.GetType();
                }
                attribute = (pluginType.Assembly.GetCustomAttributes(typeof(T), false)?[0] as T);
            }
            catch (Exception) { 
                //intent
            }
            return attribute;
        }

        internal static string GetRootAssembly()
        {
            Assembly tAss = cdeGetExecutingAssembly();
            string[] parts = tAss.FullName.Split(',');
            return parts[0];
        }
        #endregion

        #region Internal Process Helpers
        internal static bool cdeRunAsync(string pThreadName, bool TrapExceptions, cdeWaitCallback callBack, int timeout, object pState = null)
        {
            Task task = null;
            if (TrapExceptions)
            {
                try
                {
                    task=cdeRunTaskAsync(pThreadName, callBack, pState);
                }
                catch (Exception eee)
                {
                    TheBaseAssets.MySYSLOG?.WriteToLog(TSM.L(eDEBUG_LEVELS.ESSENTIALS) ? null : new TSM("cdeRunAsync", $"Exception ({eee.Message}) during task Invokation", eMsgLevel.l1_Error), 5001);
                    return false;
                }
            }
            else
                task = cdeRunTaskAsync(pThreadName, callBack, pState);
            if (timeout > 0)
            {
                if (TrapExceptions)
                {
                    try
                    {
                        task.Wait(timeout);
                    }
                    catch { 
                        //intent
                    }
                }
                else
                {
                    task.Wait(timeout);
                }
            }
            else
            {
                if (!TSM.L(eDEBUG_LEVELS.ESSENTIALS))
                {
                    task.ContinueWith(t =>
                    {
                        if (t.IsFaulted)
                        {
                            TheBaseAssets.MySYSLOG?.WriteToLog(TSM.L(eDEBUG_LEVELS.ESSENTIALS) ? null : new TSM("cdeRunAsync", $"Exception during task execution", eMsgLevel.l1_Error) { PLS = t.Exception?.ToString() }, 5001);
                        }
                    }, TaskContinuationOptions.OnlyOnFaulted);
                }
            }
            return !task.IsCanceled;
        }

        internal static void CloseOrDispose(WaitHandle asyncWaitHandle)
        {
            asyncWaitHandle?.Dispose();
        }

        internal class TaskKPIs
        {
            public int Created;
            public int WaitingForActivation;
            public int WaitingToRun;
            public int Running;
            public int WaitingForChildrenToComplete;
            public int RanToCompletion;
            public int Faulted;
            public int Canceled;
            public TimeSpan fastest;
            public TimeSpan slowest;
            public int maxStartDelay;
            public int LongRunning;
        }

        internal static TaskKPIs GetTaskKpis(TheThing pThing)
        {
            var taskKPIs = new TaskKPIs
            {
                fastest = TimeSpan.MaxValue,
                slowest = TimeSpan.MaxValue,
            };
            DateTime latestCreate = DateTime.MinValue;
            DateTime earliestCreate = DateTime.MaxValue;
            double maxStartDelay = 0;
            var globalTasks = _globalTasks.ToArray();
            foreach (var pendingTask in globalTasks)
            {
                if (pendingTask == null)
                {
                    // Unclear why this happens: race between remove and ToArray()? Null gets inserted somewhere?
                    continue;
                }
                var task = pendingTask?.task;
                bool longRunning = false;
                if (task != null)
                {
                    switch (task?.Status)
                    {
                        case TaskStatus.Created:
                            taskKPIs.Created++;
                            break;
                        case TaskStatus.WaitingForActivation:
                            taskKPIs.WaitingForActivation++;
                            break;
                        case TaskStatus.WaitingToRun:
                            taskKPIs.WaitingToRun++;
                            break;
                        case TaskStatus.Running:
                            taskKPIs.Running++;
                            break;
                        case TaskStatus.WaitingForChildrenToComplete:
                            taskKPIs.WaitingForChildrenToComplete++;
                            break;
                        case TaskStatus.RanToCompletion:
                            taskKPIs.RanToCompletion++;
                            if (pendingTask.createTime > latestCreate)
                            {
                                latestCreate = pendingTask.createTime;
                            }
                            if (pendingTask.createTime < earliestCreate)
                            {
                                earliestCreate = pendingTask.createTime;
                            }
                            _globalTasks.Remove(pendingTask);
                            break;
                        case TaskStatus.Faulted:
                            taskKPIs.Faulted++;
                            if (pendingTask.createTime > latestCreate)
                            {
                                latestCreate = pendingTask.createTime;
                            }
                            if (pendingTask.createTime < earliestCreate)
                            {
                                earliestCreate = pendingTask.createTime;
                            }
                            _globalTasks.Remove(pendingTask);
                            break;
                        case TaskStatus.Canceled:
                            taskKPIs.Canceled++;
                            if (pendingTask.createTime > latestCreate)
                            {
                                latestCreate = pendingTask.createTime;
                            }
                            if (pendingTask.createTime < earliestCreate)
                            {
                                earliestCreate = pendingTask.createTime;
                            }
                            _globalTasks.Remove(pendingTask);
                            break;
                    }
                    if ((task.CreationOptions & TaskCreationOptions.LongRunning) != 0)
                    {
                        longRunning = true;
                        taskKPIs.LongRunning++;
                    }
                }
                else
                {
                    // It's a task that was created externally (i.e. Parallel.ForEach) where the Task instance was not accessible
                    if (pendingTask.endTime != DateTime.MinValue)
                    {
                        taskKPIs.RanToCompletion++;
                        _globalTasks.Remove(pendingTask);
                    }
                    else if (pendingTask.startTime == DateTime.MinValue)
                    {
                        taskKPIs.WaitingForActivation++;
                    }
                    else
                    {
                        taskKPIs.Running++;
                    }
                    if (pendingTask.createTime > latestCreate)
                    {
                        latestCreate = pendingTask.createTime;
                    }
                    if (pendingTask.createTime < earliestCreate)
                    {
                        earliestCreate = pendingTask.createTime;
                    }
                }
                if (pendingTask.startTime != DateTime.MinValue && !longRunning)
                {
                    var startDelay = (pendingTask.startTime - pendingTask.createTime).TotalMilliseconds;
                    if (startDelay > maxStartDelay)
                    {
                        maxStartDelay = startDelay;
                    }
                }
            }
            var now = DateTime.UtcNow;
            taskKPIs.fastest = now - latestCreate;
            taskKPIs.slowest = now - earliestCreate;
            taskKPIs.maxStartDelay = (int) maxStartDelay;

            if (pThing == null) return taskKPIs;
            pThing.SetProperty("TSK_Canceled", taskKPIs.Canceled);
            pThing.SetProperty("TSK_Created", taskKPIs.Created);
            pThing.SetProperty("TSK_Fastest", taskKPIs.fastest);
            pThing.SetProperty("TSK_Faulted", taskKPIs.Faulted);
            pThing.SetProperty("TSK_RanToCompletion", taskKPIs.RanToCompletion);
            pThing.SetProperty("TSK_Running", taskKPIs.Running);
            pThing.SetProperty("TSK_Slowest", taskKPIs.slowest);
            pThing.SetProperty("TSK_WaitingForActivation", taskKPIs.WaitingForActivation);
            pThing.SetProperty("TSK_WaitingForChildrenToComplete", taskKPIs.WaitingForChildrenToComplete);
            pThing.SetProperty("TSK_WaitingToRun", taskKPIs.WaitingToRun);
            pThing.SetProperty("TSK_MaxStartDelay", taskKPIs.maxStartDelay);
            pThing.SetProperty("TSK_LongRunning", taskKPIs.LongRunning);
            return taskKPIs;
        }

        #region internal Event helpers
        internal abstract class RegisteredEventHelperBase<T> where T : MulticastDelegate
        {
            private readonly cdeConcurrentDictionary<string, T> MyRegisteredEvents = new ();

            internal List<string> GetKnownEvents()
            {
                return MyRegisteredEvents.Keys.ToList();
            }

            /// <summary>
            /// Removes all Events
            /// </summary>
            public void ClearAllEvents()
            {
                foreach (var tEventName in MyRegisteredEvents.Keys)
                {
                    MyRegisteredEvents[tEventName] = null;
                }
                MyRegisteredEvents.Clear();
            }

            /// <summary>
            /// Registers a new Event with TheThing
            /// New Events can be registerd and Fired at Runtime
            /// </summary>
            /// <param name="pEventName">Name of the Event to Register</param>
            /// <param name="pCallback">Callback called when the event fires</param>
            public T RegisterEvent(string pEventName, T pCallback)
            {
                if (pCallback == null || string.IsNullOrEmpty(pEventName)) return null;
                return MyRegisteredEvents.AddOrUpdate(pEventName, (key) => pCallback, (key, existingAction) =>
                {
                    existingAction = Delegate.Remove(existingAction, pCallback) as T;
                    existingAction = Delegate.Combine(existingAction, pCallback) as T;
                    return existingAction;
                });
            }

            /// <summary>
            /// Unregisters a callback for a given Event Name
            /// </summary>
            /// <param name="pEventName">Name of the Event to unregister</param>
            /// <param name="pCallback">Callback to unregister</param>
            public bool UnregisterEvent(string pEventName, T pCallback)
            {
                if (!string.IsNullOrEmpty(pEventName) && MyRegisteredEvents.ContainsKey(pEventName))
                {
                    if (pCallback == null)
                        MyRegisteredEvents[pEventName] = null;
                    else
                    {
                        MyRegisteredEvents.AddOrUpdate(pEventName, (key) => null, (key, action) =>
                        {
                            action = Delegate.Remove(action, pCallback) as T;
                            return action;
                        });
                    }
                    return true;
                }
                return false;
            }

            /// <summary>
            /// Returns true if the event specified exists in the Eventing System of TheThing
            /// </summary>
            /// <param name="pEventName"></param>
            /// <returns></returns>
            public bool HasRegisteredEvents(string pEventName)
            {
                return (!string.IsNullOrEmpty(pEventName) && MyRegisteredEvents.ContainsKey(pEventName) && MyRegisteredEvents[pEventName] != null);
            }

            internal bool HasRegisteredEvents()
            {
                return MyRegisteredEvents.Any();
            }

            /// <summary>
            /// Fires the given Event.
            /// Every TheThing can register and Fire any Event on any event.
            /// New Events can be defined at Runtime, registered and fired
            /// </summary>
            /// <param name="pEventName">Name of the Event to Fire</param>
            /// <param name="doFire">Action that will invoke the actual action for the event. This allows for the caller to provide arguments to the invokation.</param>
            protected void FireEvent(string pEventName, Action<T> doFire)
            {
                if (!string.IsNullOrEmpty(pEventName) && MyRegisteredEvents.TryGetValue(pEventName, out var action))
                {
                    doFire(action);
                }
            }
        }
        internal class RegisteredEventHelper<T1> : RegisteredEventHelperBase<Action<T1>>
        {
            /// <summary>
            /// Fires the given Event.
            /// Every TheThing can register and Fire any Event on any event.
            /// New Events can be defined at Runtime, registered and fired
            /// </summary>
            /// <param name="pEventName">Name of the Event to Fire</param>
            /// <param name="sender">this pointer or any other ICDETHing that will be handed to the callback. If set to null, "this" will be used </param>
            /// <param name="FireAsync">If set to true, the callback is running on a new Thread</param>
            /// <param name="pFireEventTimeout">Timeout after which the event call is abandoned. -1 for infinite</param>
            public void FireEvent(string pEventName, T1 sender, bool FireAsync, int pFireEventTimeout = -1)
            {
                base.FireEvent(pEventName, (action) => TheCommonUtils.DoFireEvent(action, sender, FireAsync, pFireEventTimeout));
            }

        }
        internal class RegisteredEventHelper<T1, T2> : RegisteredEventHelperBase<Action<T1, T2>>
        {
            /// <summary>
            /// Fires the given Event.
            /// Every TheThing can register and Fire any Event on any event.
            /// New Events can be defined at Runtime, registered and fired
            /// </summary>
            /// <param name="pEventName">Name of the Event to Fire</param>
            /// <param name="sender">this pointer or any other ICDETHing that will be handed to the callback. If set to null, "this" will be used </param>
            /// <param name="pPara">Parameter to be handed with the Event</param>
            /// <param name="FireAsync">If set to true, the callback is running on a new Thread</param>
            /// <param name="pFireEventTimeout">Timeout after which the event call is abandoned. -1 for infinite</param>
            public void FireEvent(string pEventName, T1 sender, T2 pPara, bool FireAsync, int pFireEventTimeout = -1)
            {
                base.FireEvent(pEventName, (action) => TheCommonUtils.DoFireEvent(action, sender, pPara, FireAsync, pFireEventTimeout));
            }
        }

        #endregion

        internal static void DoFireEvent<T>(Action<T, TheProcessMessage> action, T Para1, TheProcessMessage pMsg, bool FireAsync, int pFireEventTimeout = 0)
        {
            if (FireAsync)
            {
                if (pFireEventTimeout < 0)
                    pFireEventTimeout = TheBaseAssets.MyServiceHostInfo.EventTimeout;
                if (pFireEventTimeout == 0)
                {
                    TheCommonUtils.cdeRunAsync("cdePEvent", true, (o) => action(Para1, pMsg), null);
                }
                else
                {
                    DoFireEventParallelInternal(action, a =>
                    {
                        var innerAction = (a as Action<T, TheProcessMessage>);
                        if (innerAction == null)
                        {
                            // This should never happen
                        }
                        innerAction?.Invoke(Para1, pMsg);
                    }, pFireEventTimeout);
                }
            }
            else
            {

                try
                {
                    action(Para1, pMsg);
                }
                catch
                {
                    // Repurposing timeout KPIs as FireAsync is (currently) a global setting
                    TheCDEKPIs.IncrementKPI(eKPINames.EventTimeouts);
                    TheCDEKPIs.IncrementKPI(eKPINames.TotalEventTimeouts);
                }
            }
        }

        private static void DoFireEventParallelInternal(Delegate action, Action<Delegate> invoker, int pFireEventTimeout)
        {
            var handlers = action?.GetInvocationList();
            var tCreateTime = DateTime.UtcNow; // UtcNow is significantly faster and we only need elapsed time here
            Parallel.ForEach(handlers, new ParallelOptions { MaxDegreeOfParallelism = 10 }, innerAction =>
            {
                PendingTask pendingTask = null;
                var tStartTime = DateTime.UtcNow; // UtcNow is significantly faster and we only need elapsed time here
                if (TheBaseAssets.MyServiceHostInfo.EnableTaskKPIs)
                {
                    pendingTask = new PendingTask { startTime = tStartTime, createTime = tCreateTime, };
                    _globalTasks.Add(pendingTask);
                }
                invoker(innerAction);

                var now = DateTime.UtcNow;
                if (pendingTask != null)
                {
                    pendingTask.endTime = now;
                }
                var exeSinceCreate = now.Subtract(tCreateTime).TotalMilliseconds;
                if (exeSinceCreate > pFireEventTimeout)
                {
                    var exeSinceStart = (now - tStartTime).TotalMilliseconds;
                    //CODE-REVIEW: this is very dangerous to WriteToLog here especially if this is happening during the systemlog already writing. We either need to exclude "RunAsync" by default from SystemLoggin and have it turned on or keep the log level hight to avoid collisions
                    var outputMsg = innerAction.Method.Name;
                    TheBaseAssets.MySYSLOG?.WriteToLog(TSM.L(eDEBUG_LEVELS.VERBOSE) ? null : new TSM("RunAsync", $"DoFireEventTPM Async timed out {pFireEventTimeout} ms in Target:{outputMsg} - elapsed: {exeSinceCreate}, since start: {exeSinceStart}", eMsgLevel.l2_Warning), 5002);
                    TheCDEKPIs.IncrementKPI(eKPINames.EventTimeouts);
                    TheCDEKPIs.IncrementKPI(eKPINames.TotalEventTimeouts);
                }
            });
        }
        private static readonly TaskCreationOptions defaultTaskCreationOptions = TaskCreationOptions.DenyChildAttach | TaskCreationOptions.PreferFairness;
        private sealed class PendingTask
        {
            public Task task;
            public DateTime startTime;
            public DateTime createTime;
            public DateTime endTime;
        }
        private static readonly List<PendingTask> _globalTasks = new ();

        /// <summary>
        /// Helper to shield from platform differences when returning a value from a function that is conditionally compiled with the async keyword,
        /// </summary>
        /// <typeparam name="T">Type of the task being returned.</typeparam>
        /// <param name="task">Task to be returned from the conditionally compiled async function.</param>
        /// <returns></returns>
        internal static Task<T>TaskOrResult<T>(Task<T> task)
        {
            return task;
        }

        /// <summary>
        /// Helper to shield from platform differences when returning a value from a function that is conditionally compiled with the async keyword
        /// </summary>
        /// <typeparam name="T">Type of the Task being returned.</typeparam>
        /// <param name="result">Value to be returned from the conditionally compiled async function.</param>
        /// <returns></returns>
        internal static T TaskOrResult<T>(T result)
        {
            return result;
        }

        internal static cdePlatform GetAssemblyPlatform(Assembly tAss, bool bAdjustForHostProcess, bool bDiagnostics, out string diagnosticsInfo)
        {
            if (tAss == null)
                tAss = Assembly.GetExecutingAssembly();
            if (tAss == null)
                tAss = typeof(TheCommonUtils).Assembly;
            diagnosticsInfo = string.Empty;
            tAss.ManifestModule.GetPEKind(out var assemblyPEKind, out var assemblyPlatform);
            var runtimeVersion = tAss.ImageRuntimeVersion;
            string targetFrameworkSku = "";
            if (runtimeVersion.StartsWith("v2.0"))
            {
                // Net 3.5 (can also be 3.0 or 2.0, but there's no easy way to distinguish them and we only care about Net 3.5 anymore)
                targetFrameworkSku = ".NETFramework,Version=v3.5";
            }
            else
            {
                var targetFrameworkData = tAss.GetCustomAttributesData()?.FirstOrDefault(at => at.AttributeType.FullName == typeof(System.Runtime.Versioning.TargetFrameworkAttribute).FullName);
                var nameArg = targetFrameworkData?.ConstructorArguments[0];
                targetFrameworkSku = nameArg?.Value?.ToString();
            }
            var targetFramework = new FrameworkName(targetFrameworkSku);

            if (bDiagnostics)
            {
                diagnosticsInfo += $"AssemblyInfo: {tAss.Location},{runtimeVersion},{targetFrameworkSku},{assemblyPEKind},{assemblyPlatform}\r\n";
                diagnosticsInfo += (Directory.EnumerateFiles(Path.GetDirectoryName(tAss.Location)).Aggregate("", (s, f) => $"{s} {f}"));
            }
            return GetCDEPlatform(assemblyPlatform, targetFramework, assemblyPEKind, bAdjustForHostProcess);
        }

        private static cdePlatform GetCDEPlatform(ImageFileMachine assemblyPlatform, FrameworkName targetFramework, PortableExecutableKinds pPEKind, bool bAdjustForHostProcess)
        {
            cdePlatform tPluginPlatform = cdePlatform.NOTSET;

            switch (targetFramework.Identifier)
            {
                case ".NETStandard":
                    switch (targetFramework.Version.Major)
                    {
                        case 2:
                            if (targetFramework.Version.Minor==1)
                                tPluginPlatform = cdePlatform.NETSTD_V21;
                            else
                                tPluginPlatform = cdePlatform.NETSTD_V20;
                            break;
                        default:
                            break;
                    }
                    break;
                case ".NETFramework":
                    switch (targetFramework.Version.Major)
                    {
                        case 4:
                            switch (targetFramework.Version.Minor)
                            {
                                case 0:
                                    switch (assemblyPlatform)
                                    {
                                        case ImageFileMachine.AMD64:
                                        case ImageFileMachine.IA64:
                                            tPluginPlatform = cdePlatform.NETV4_64;
                                            break;

                                        case ImageFileMachine.I386:
                                            tPluginPlatform = IsI386Image64Bit(pPEKind, bAdjustForHostProcess) ? cdePlatform.NETV4_64 : cdePlatform.NETV4_32;
                                            break;
                                        default:
                                            break;
                                    }
                                    break;
                                case 5:
                                case 6:
                                case 7:
                                case 8: //We dont plan any special additions for 4.8 - maybe with 5.0 and need to add
                                    switch (assemblyPlatform)
                                    {
                                        case ImageFileMachine.AMD64:
                                        case ImageFileMachine.IA64:
                                            tPluginPlatform = cdePlatform.X64_V3;
                                            break;

                                        case ImageFileMachine.I386:
                                            tPluginPlatform = IsI386Image64Bit(pPEKind, bAdjustForHostProcess) ? cdePlatform.X64_V3 : cdePlatform.X32_V4;
                                            break;
                                        default:
                                            break;
                                    }
                                    break;
                                default:
                                    break;
                            }
                            break;
                        case 3:
                            if (targetFramework.Version.Minor == 5)
                            {
                                switch (assemblyPlatform)
                                {
                                    case ImageFileMachine.AMD64:
                                    case ImageFileMachine.IA64:
                                        // not supported/does not exist (note X64_V3 denotes .Net 4.5 64 bit)
                                        break;

                                    case ImageFileMachine.I386:
                                        tPluginPlatform = cdePlatform.X32_V3;
                                        break;
                                    default:
                                        break;
                                }
                            }
                            break;
                        default:
                            // not supported
                            break;
                    }
                    break;
            }
            return tPluginPlatform;
        }

        private static bool IsI386Image64Bit(PortableExecutableKinds pPEKind, bool bAdjustForHostProcess)
        {
            bool bIs64Bit;
            if (bAdjustForHostProcess)
            {
                bIs64Bit = Environment.Is64BitProcess; // regardless of PEKind, if it's loaded in a 64bit process it's 64bit capable
            }
            else
            {
                if (
                    ((pPEKind & PortableExecutableKinds.ILOnly) != 0 || (pPEKind & PortableExecutableKinds.PE32Plus) != 0)
                    && (pPEKind & PortableExecutableKinds.Required32Bit) == 0 && (pPEKind & PortableExecutableKinds.Preferred32Bit) == 0)
                    bIs64Bit = true;
                else
                    bIs64Bit = false;
            }

            return bIs64Bit;
        }

        static string GetExceptionMessageWithInnerHelper(Exception e, bool includeStacktrace)
        {
            if (e.InnerException != null)
            {
                return e.Message + (includeStacktrace ? e.StackTrace : "") + " Inner: " + GetAggregateExceptionMessage(e.InnerException, includeStacktrace);
            }
            return e.Message + (includeStacktrace ? e.StackTrace : "");
        }
        #endregion

        #region internal File Helpers
        /// <summary>
        /// Saves the content of a message to a file in ClientBin and returns the name of the file, or null if the name was refused.
        /// </summary>
        /// <param name="pMessage">Message with the content</param>
        /// <param name="command">Command and file name</param>
        /// <param name="PathAdd">Folder in ClientBin to save to</param>
        /// <param name="pMayWriteUpdates">True for a file push, which may add to the update packages of the node</param>
        internal static string SaveBlobToDisk(TSM pMessage, string[] command, string PathAdd, bool pMayWriteUpdates = false)
        {
            byte[] fileBytes = null;
            bool IsImage = false;   
            string Extension = "";
            string tTargetFileName = command[1];
            string FinalFileName = null;
            if (pMessage.PLB != null && pMessage.PLB.Length > 0)
            {
                fileBytes = pMessage.PLB;
                if (!tTargetFileName.Contains(Path.DirectorySeparatorChar) && !tTargetFileName.Contains(Path.AltDirectorySeparatorChar))
                {
                    // CODE REVIEW: While this is more correct than tTargetFileName.ToUpper().EndsWith("PNG") it is also more stricts (i.e. foo.myPNG will not longer match). ARe there use cases for the less stringent match?
                    var extension = Path.GetExtension(tTargetFileName).ToUpper();
                    if (String.Equals(extension, ".PNG", StringComparison.OrdinalIgnoreCase) || String.Equals(extension, ".JPG", StringComparison.OrdinalIgnoreCase) || String.Equals(extension, ".JPEG", StringComparison.OrdinalIgnoreCase))
                    {
                        Extension = extension;
                        tTargetFileName = Path.Combine("IMAGES", tTargetFileName);
                        IsImage = true;
                    }
                    else if (String.Equals(extension, ".CSS", StringComparison.OrdinalIgnoreCase))
                    {
                        tTargetFileName = Path.Combine("CSS", tTargetFileName);
                    }
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(pMessage.PLS))
                {
                    if (pMessage.PLS.StartsWith("data:"))
                    {
                        string[] fParts = cdeSplit(pMessage.PLS, "base64,", false, false);
                        if (!tTargetFileName.Contains(Path.DirectorySeparatorChar) && !tTargetFileName.Contains(Path.AltDirectorySeparatorChar))
                        {
                            if (fParts[0].Contains("image"))
                            {
                                tTargetFileName = Path.Combine("IMAGES", tTargetFileName);
                                IsImage = true;
                                Extension = Path.GetExtension(tTargetFileName).ToUpper();
                            }
                            else if (fParts[0].Contains("css"))
                                tTargetFileName = Path.Combine("CSS", tTargetFileName);
                        }
                        if (fParts.Length > 1)
                            fileBytes = Convert.FromBase64String(fParts[1]);
                    }
                    else
                    {
                        fileBytes = TheCommonUtils.CUTF8String2Array(pMessage.PLS);
                    }
                }
            }
            if (fileBytes != null && fileBytes.Length > 0 && command.Length > 1)
            {
                // Flood / disk-exhaustion guard: refuse an oversized blob before it is written. This is the
                // untrusted write path (NMI user data, scenes, uploaded images; a file push is already
                // blocked on a cloud relay), so a hard ceiling bounds how much one message can land on disk.
                long tMaxWrite = cdeMaxClientBinWriteBytes();
                if (tMaxWrite > 0 && fileBytes.LongLength > tMaxWrite)
                {
                    TheBaseAssets.MySYSLOG.WriteToLog(454, TSM.L(eDEBUG_LEVELS.OFF) ? null : new TSM(eEngineName.ContentService, string.Format("A ClientBin write of {0} bytes was denied: it exceeds the {1}-byte limit (MaxClientBinWriteBytes)", fileBytes.LongLength, tMaxWrite), eMsgLevel.l1_Error), true);
                    return null;
                }
                TheBaseAssets.MySYSLOG.WriteToLog(454, TSM.L(eDEBUG_LEVELS.ESSENTIALS) ? null : new TSM(eEngineName.ContentService, string.Format("FilePush requested {0} {1}", command.Length, fileBytes.Length), eMsgLevel.l6_Debug), true);
                string FileToReturn = "";
                try
                {
                    bool IsAnUpdate = false;
                    if (!IsDeviceSenderType(TheBaseAssets.MyServiceHostInfo.MyDeviceInfo.SenderType) && ISM.TheISMManager.HasISMExtension(tTargetFileName)) //IDST-OK: No Update storage for "Devices"
                    {
                        if (command[0].Equals("CDE_UPDPUSH"))
                            IsAnUpdate = true;
                        if (!tTargetFileName.ToLower().Contains("updates"))
                            tTargetFileName = Path.Combine("Updates", tTargetFileName);
                    }
                    if (command[0].Equals("SCENE"))
                    {
                        tTargetFileName = Path.Combine("Scenes", tTargetFileName);
                    }
                    FinalFileName = tTargetFileName;
                    // A write target must not carry a query string. Truncating at '?' here used to drop
                    // whatever followed it, so a name such as "x?.cdeUserData" was written as "x" - losing
                    // the extension the caller enforced. A '?' is not a valid file name character anyway,
                    // so a target that contains one is refused rather than rewritten.
                    if (tTargetFileName.IndexOf('?') >= 0)
                    {
                        TheBaseAssets.MySYSLOG.WriteToLog(454, TSM.L(eDEBUG_LEVELS.OFF) ? null : new TSM(eEngineName.ContentService, string.Format("FilePush with a '?' in its name was denied: {0}", tTargetFileName), eMsgLevel.l1_Error), true);
                        return null;
                    }
                    if (!string.IsNullOrEmpty(PathAdd))
                        FinalFileName = Path.Combine(PathAdd.ToLower(), FinalFileName);
                    FileToReturn = cdeFixupFileNameInClientBin(FinalFileName, true, pMayWriteUpdates);
                    if (string.IsNullOrEmpty(FileToReturn))
                        return null;
                    // Per-user quota: when this write lands in a user's own folder, refuse it if the folder
                    // would then hold more than the allowed total. This bounds how much one account can store
                    // (or how many files it can accumulate) on the cloud drive, flooding the disk over time.
                    long tPerUserMax = cdeMaxClientBinBytesPerUser();
                    if (tPerUserMax > 0)
                    {
                        string tUserDir = cdeClientBinUserFolder(FileToReturn);
                        if (tUserDir != null && Directory.Exists(tUserDir))
                        {
                            var tComparison = cdeIsFileSystemCaseSensitive() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                            long tUsed = 0;
                            foreach (string tExisting in Directory.EnumerateFiles(tUserDir, "*", SearchOption.AllDirectories))
                            {
                                if (string.Equals(tExisting, FileToReturn, tComparison))
                                    continue; // an overwrite replaces the file, so its current copy is not counted
                                try { tUsed += new FileInfo(tExisting).Length; } catch (Exception) { /* a file removed mid-scan is ignored */ }
                            }
                            if (tUsed + fileBytes.LongLength > tPerUserMax)
                            {
                                TheBaseAssets.MySYSLOG.WriteToLog(454, TSM.L(eDEBUG_LEVELS.OFF) ? null : new TSM(eEngineName.ContentService, string.Format("A ClientBin write was denied: the user folder would exceed the {0}-byte per-user quota (MaxClientBinBytesPerUser)", tPerUserMax), eMsgLevel.l1_Error), true);
                                return null;
                            }
                        }
                    }
                    CreateDirectories(FileToReturn);

                    TheBaseAssets.MySYSLOG.WriteToLog(454, TSM.L(eDEBUG_LEVELS.ESSENTIALS) ? null : new TSM(eEngineName.ContentService, string.Format("FilePush writes to: {0}", FileToReturn), eMsgLevel.l6_Debug), true);

                    FileStream _FileStream = new (FileToReturn, FileMode.Create, FileAccess.Write);
                    _FileStream.Write(fileBytes, 0, fileBytes.Length);
                    _FileStream.Dispose();
                    if (IsImage)
                    {
#if CDE_GRAPHICS
                        System.Drawing.Imaging.ImageFormat tFormat = System.Drawing.Imaging.ImageFormat.Jpeg;
                        if (Extension.Equals(".PNG"))
                            tFormat = System.Drawing.Imaging.ImageFormat.Png;
                        byte[] tThumb = CreateImageThumbnail(fileBytes, 75, 75, tFormat);
                        string ThumbLink = FileToReturn.Substring(0, FileToReturn.LastIndexOf('.'));
                        ThumbLink += "_s" + Extension;
                        _FileStream = new System.IO.FileStream(ThumbLink, System.IO.FileMode.Create, System.IO.FileAccess.Write);
                        _FileStream.Write(tThumb, 0, tThumb.Length);
                        _FileStream.Close();
#endif
                    }
                    if (IsAnUpdate && TheBaseAssets.MyApplication.MyISMRoot != null)
                    {
                        string[] tcmds = pMessage.PLS.Split(':');
                        if (tcmds.Length > 1 && TheCommonUtils.CBool(tcmds[0]) && TheBaseAssets.MyServiceHostInfo.cdePlatform.ToString() == tcmds[1])
                        {
                            TheBaseAssets.MyApplication.MyISMRoot.AddPluginPackageForInstall(FileToReturn, true);
                            if (TheBaseAssets.MyServiceHostInfo.AllowRemoteAdministration && TheBaseAssets.MyServiceHostInfo.AllowAutoUpdate && TheBaseAssets.MyApplication?.MyISMRoot?.IsUpdateAvailable() == true)
                            {
                                TheBaseAssets.MySYSLOG.WriteToLog(401, TSM.L(eDEBUG_LEVELS.VERBOSE) ? null : new TSM(eEngineName.ContentService, $"Launching Updater", eMsgLevel.l3_ImportantMessage));
                                TheBaseAssets.MyApplication.MyISMRoot.LaunchUpdater(null, null,null, true);
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    TheBaseAssets.MySYSLOG.WriteToLog(454, TSM.L(eDEBUG_LEVELS.OFF) ? null : new TSM(eEngineName.ContentService, string.Format("Error Writing FILEPUSH {0}", FileToReturn), eMsgLevel.l1_Error, e.ToString()), true);
                }
            }
            return FinalFileName;
        }

        static cdeConcurrentDictionary<string, object> _logFileLocks = null;
        internal static void LogDataToFile(string fileName, Dictionary<string, object> logInfo, string logSource, string sourceItem)
        {
            _logFileLocks ??= new cdeConcurrentDictionary<string, object>();
            var _logFileLock = _logFileLocks.GetOrAdd(fileName, f => new object());
            int retriesLeft = 0;
            do
            {
                try
                {
                    if (retriesLeft > 0)
                    {
                        logInfo["LogRetryCount"] = retriesLeft == 0 ? retriesLeft : 100 - retriesLeft;
                    }
                    var loginfoJson = TheCommonUtils.SerializeObjectToJSONString(logInfo);
                    lock (_logFileLock)
                    {
                        File.AppendAllText(fileName, $"{loginfoJson},\r\n");
                    }
                    retriesLeft = 0;
                }
                catch (Exception e)
                {
                    if (retriesLeft <= 0)
                    {
                        retriesLeft = 100;
                    }
                    else
                    {
                        retriesLeft--;
                        if (retriesLeft < 50)
                        {
                            Thread.Sleep(100);
                        }
                        if (retriesLeft <= 0)
                        {
                            TheBaseAssets.MySYSLOG.WriteToLog(78301, TSM.L(eDEBUG_LEVELS.OFF) ? null : new TSM("TheOPCTag", $"[{logSource}] Unable to log data to file after retries: {sourceItem}", eMsgLevel.l2_Warning, e.ToString()));
                        }
                    }
                }
            } while (retriesLeft > 0);

        }

        internal static string GetCurrentAppDomainBaseDirWithTrailingSlash()
        {
            var baseDirectory = TheBaseAssets.MyServiceHostInfo?.BaseDirectory;
            if (string.IsNullOrEmpty(baseDirectory))
                baseDirectory = AppDomain.CurrentDomain.BaseDirectory;

            if (!string.IsNullOrEmpty(baseDirectory) && !baseDirectory.EndsWith(Path.DirectorySeparatorChar.ToString()))
                baseDirectory += Path.DirectorySeparatorChar.ToString();
            return baseDirectory;
        }

        internal static string GetTargetFolder(bool IsUSB, bool FallbackToHD)
        {
            if (!IsUSB) return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) + "\\";
            DriveInfo[] drives = DriveInfo.GetDrives();

            foreach (DriveInfo drive in drives)
            {
                if (drive.DriveType == DriveType.Removable && drive.IsReady)
                    return drive.RootDirectory.Root.FullName;
            }
            if (FallbackToHD)
                return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) + "\\";
            else
                return null;
        }

        internal static byte[] LoadBlobFromDisk(string tTargetFileName, string pathAdd)
        {
            if (tTargetFileName == null) return null;

            string finalFileName = tTargetFileName;
            if (tTargetFileName.Contains("?"))
                finalFileName = tTargetFileName.Substring(0, tTargetFileName.IndexOf("?"));
            if (!string.IsNullOrEmpty(pathAdd))
                finalFileName = pathAdd.ToLower() + "\\" + finalFileName;
            string fileToReturn = cdeFixupFileNameInClientBin(finalFileName);
            if (!cdeFileExists(fileToReturn)) return null;
            byte[] returnValue = null;
            try
            {
                using (FileStream fr = new (fileToReturn, FileMode.Open))
                {
                    using (BinaryReader br = new (fr))
                    {
                        returnValue = br.ReadBytes((int)fr.Length);
                    }
                }
            }
            catch (Exception)
            {
                //intent
            }
            return returnValue;
        }

        internal static bool DeleteFromDisk(string tTargetFileName, string pathAdd)
        {
            string finalFileName = tTargetFileName;
            if (tTargetFileName.Contains("?"))
                finalFileName = tTargetFileName.Substring(0, tTargetFileName.IndexOf("?"));
            if (!string.IsNullOrEmpty(pathAdd))
                finalFileName = pathAdd.ToLower() + "\\" + finalFileName;
            string fileToReturn = cdeFixupFileNameInClientBin(finalFileName, true);
            if (!cdeFileExists(fileToReturn)) return false;
            try
            {
                File.Delete(fileToReturn);
            }
            catch
            {
                return false;
            }
            return true;
        }

        internal static string cdeFixupFileName(string pFilePath, bool AllowCacheAccess)
        {
            if (pFilePath == null || string.IsNullOrEmpty(TheBaseAssets.MyServiceHostInfo.ClientBinRootDirectory))
            {
                return null;
            }
            string fileToReturn = TheBaseAssets.MyServiceHostInfo.ClientBinRootDirectory;
            if (!pFilePath.StartsWith("clientbin", StringComparison.CurrentCultureIgnoreCase))
            {
                fileToReturn = Path.Combine(fileToReturn, "ClientBin");
            }
            if (!pFilePath.StartsWith(fileToReturn, StringComparison.CurrentCultureIgnoreCase))
            {
                if (pFilePath.StartsWith("\\") || pFilePath.StartsWith("/"))
                {
                    pFilePath = pFilePath.Substring(1);
                }
                if (cdeIsFileSystemCaseSensitive()) 
                {
                    fileToReturn = Path.Combine(fileToReturn, pFilePath.ToLower());
                    fileToReturn = fileToReturn.Replace("clientbin", "ClientBin"); //Fixup for Mono being case sensitive and our ClientBin is now spelled with C and B
                }
                else
                {
                    fileToReturn = Path.Combine(fileToReturn, pFilePath);
                }
            }
            else
            {
                //fixup ran already. dont add path again
                fileToReturn = pFilePath;
                if (cdeIsFileSystemCaseSensitive()) 
                {
                    fileToReturn = fileToReturn.Replace("clientbin", "ClientBin"); //Fixup for Mono being case sensitive and our ClientBin is now spelled with C and B
                }
            }
            if (fileToReturn.StartsWith("/") || Path.DirectorySeparatorChar == '/')//IsMono())
            {
                fileToReturn = fileToReturn.Replace('\\', '/');
            }
            else
            {
                fileToReturn = fileToReturn.Replace('/', '\\');
            }
            if (!AllowCacheAccess && (fileToReturn.ToLower().Contains("\\cache") || fileToReturn.ToLower().Contains("/cache")))
                return "";
            return fileToReturn;
        }

        /// <summary>
        /// Fixes up a file name that was sent by another node or a client and returns its full path.
        /// Returns null if the name points to a location outside of the ClientBin folder or into a folder the engine keeps for itself, and an empty string if cdeFixupFileName has no path for it.
        /// </summary>
        /// <param name="pFilePath">File name as it was sent</param>
        /// <param name="pForWrite">True if the file is going to be written or deleted</param>
        /// <param name="pMayWriteUpdates">True if the file may be written to the update packages of the node</param>
        internal static string cdeFixupFileNameInClientBin(string pFilePath, bool pForWrite = false, bool pMayWriteUpdates = false)
        {
            // A name from another node or a client must never traverse directories: a ".." segment
            // normalizes away inside Path.GetFullPath below, so it has to be rejected on the raw input,
            // before it is collapsed. Without this a caller could leave its intended sub-folder (for
            // example a user's own folder) and reach the ClientBin root while still passing the
            // ClientBin-containment check further down.
            if (cdePathHasParentSegment(pFilePath))
            {
                TheBaseAssets.MySYSLOG?.WriteToLog(5017, TSM.L(eDEBUG_LEVELS.OFF) ? null : new TSM("CommonUtils", "Access to a file name with a parent-directory segment ('..') was denied", eMsgLevel.l1_Error));
                return null;
            }
            // Optional lock-down: when this node is configured to keep ClientBin read-only, no write is
            // let through the chokepoint. Reads (pForWrite == false) are unaffected, and both write callers
            // (SaveBlobToDisk, DeleteFromDisk) already treat a null result as "nothing written".
            if (pForWrite && cdeIsClientBinWriteBlocked())
            {
                TheBaseAssets.MySYSLOG?.WriteToLog(5017, TSM.L(eDEBUG_LEVELS.OFF) ? null : new TSM("CommonUtils", "A write to ClientBin was denied because this node is configured read-only (ClientBinReadOnly)", eMsgLevel.l1_Error));
                return null;
            }
            string tFile = cdeFixupFileName(pFilePath, false);
            if (string.IsNullOrEmpty(tFile))
                return "";
            try
            {
                string tClientBin = Path.GetFullPath(Path.Combine(TheBaseAssets.MyServiceHostInfo.ClientBinRootDirectory, "ClientBin"));
                string tFullPath = Path.GetFullPath(tFile);
                var tComparison = cdeIsFileSystemCaseSensitive() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                if (tFullPath.Equals(tClientBin, tComparison) || tFullPath.StartsWith(tClientBin + Path.DirectorySeparatorChar, tComparison))
                {
                    string tFolder = cdeGetClientBinFolder(tFullPath.Substring(tClientBin.Length));
                    bool tIsClosed = tFolder == "cache" || tFolder == "backups" || tFolder == "config";
                    bool tIsReadOnly = tFolder == "scripts" || (tFolder == "updates" && !pMayWriteUpdates);
                    if (!tIsClosed && !(pForWrite && tIsReadOnly))
                        return tFullPath;
                }
            }
            catch (Exception)
            {
                //a name that cannot be resolved is refused
            }
            TheBaseAssets.MySYSLOG?.WriteToLog(5017, TSM.L(eDEBUG_LEVELS.OFF) ? null : new TSM("CommonUtils", "Access to a file outside of ClientBin or in a folder of the engine was denied", eMsgLevel.l1_Error));
            return null;
        }

        /// <summary>
        /// Letters a file system that ignores case may read for a character outside of ASCII, where char.ToUpperInvariant does not give them:
        /// Windows reads ı and ſ as I and S, a file system that folds case fully reads ß and the ligatures as two or three letters.
        /// </summary>
        private static readonly Dictionary<char, string> MyAsciiLetters = new()
        {
            ['İ'] = "i", ['ı'] = "i", ['ſ'] = "s", ['K'] = "k", ['ß'] = "ss", ['ẞ'] = "ss",
            ['ﬀ'] = "ff", ['ﬁ'] = "fi", ['ﬂ'] = "fl", ['ﬃ'] = "ffi", ['ﬄ'] = "ffl", ['ﬅ'] = "st", ['ﬆ'] = "st"
        };

        /// <summary>
        /// Returns the folder a path below ClientBin leads into, in lower case. It is the name of an engine folder (cache, backups, config, scripts or updates) if the file system may open that folder for the path:
        /// a name from another node or a client reaches neither cache, with the copies __cacheold and __cachetorestore that backup and restore make of it, nor backups and config.
        /// It can read scripts and updates, but not write them; only a file push writes updates.
        /// </summary>
        /// <param name="pPathInClientBin">The path below ClientBin as Path.GetFullPath returns it, which has replaced the short name of an existing entry with its long name</param>
        private static string cdeGetClientBinFolder(string pPathInClientBin)
        {
            string[] tParts = pPathInClientBin.Split(new[] { Path.DirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            if (tParts.Length == 0)
                return "";
            //Windows also opens a folder with a stream name, dots or spaces behind its name
            var tFolder = new StringBuilder();
            foreach (char c in tParts[0].Split(':')[0].ToLowerInvariant())
            {
                if (c < 128)
                    tFolder.Append(c);
                else if (MyAsciiLetters.TryGetValue(c, out string tLetters))
                    tFolder.Append(tLetters);
                else if (char.ToUpperInvariant(c) < 128)
                    tFolder.Append(char.ToLowerInvariant(char.ToUpperInvariant(c)));
                else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.Format) //A file system may ignore a format character such as U+200C
                    tFolder.Append(c);
            }
            string tFolderName = tFolder.ToString().TrimEnd('.', ' ');
            //__cacheold, __cachetorestore and any other name that starts like them
            if (tFolderName.StartsWith("__cach", StringComparison.Ordinal))
                return "cache";
            return tFolderName;
        }

        /// <summary>
        /// True if any segment of the path is a parent-directory reference ("..").
        /// The check is on the raw name as it was sent, because Path.GetFullPath later collapses "..",
        /// which would hide the traversal. A trailing space is trimmed so ".. " is caught the way the
        /// file system would read it; "." (current directory) is harmless and is not rejected.
        /// </summary>
        private static bool cdePathHasParentSegment(string pFilePath)
        {
            if (string.IsNullOrEmpty(pFilePath))
                return false;
            foreach (string tSeg in pFilePath.Split('/', '\\'))
            {
                if (tSeg.TrimEnd(' ') == "..")
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The default ceiling, in bytes, for a single untrusted write into ClientBin on a cloud relay
        /// (NMI user data, scenes, uploaded images). It bounds a flooding / disk-exhaustion attempt without
        /// affecting a controller or edge node, which stay unlimited unless MaxClientBinWriteBytes is set.
        /// </summary>
        private const long cdeDefaultCloudMaxClientBinWriteBytes = 16L * 1024 * 1024;

        /// <summary>
        /// The largest single write allowed into ClientBin, in bytes, or 0 for no limit.
        /// An explicit MaxClientBinWriteBytes setting is honoured on every node (0 removes the limit);
        /// with no setting, a cloud relay falls back to the built-in default and every other node is unlimited.
        /// </summary>
        private static long cdeMaxClientBinWriteBytes()
        {
            string tSetting = TheBaseAssets.MySettings?.GetSetting("MaxClientBinWriteBytes");
            if (!string.IsNullOrEmpty(tSetting))
                return TheCommonUtils.CLng(tSetting);
            return TheBaseAssets.MyServiceHostInfo != null && TheBaseAssets.MyServiceHostInfo.IsCloudService
                ? cdeDefaultCloudMaxClientBinWriteBytes : 0;
        }

        /// <summary>
        /// The default ceiling, in bytes, for the total a single user's folder may hold under ClientBin on a
        /// cloud relay. It bounds how much one account can accumulate on the cloud drive. A controller or edge
        /// node is unlimited unless MaxClientBinBytesPerUser is set explicitly.
        /// </summary>
        private const long cdeDefaultCloudMaxClientBinBytesPerUser = 64L * 1024 * 1024;

        /// <summary>
        /// The largest total size, in bytes, one user's folder under ClientBin may hold, or 0 for no limit.
        /// An explicit MaxClientBinBytesPerUser setting is honoured on every node (0 removes the limit);
        /// with no setting, a cloud relay falls back to the built-in default and every other node is unlimited.
        /// </summary>
        private static long cdeMaxClientBinBytesPerUser()
        {
            string tSetting = TheBaseAssets.MySettings?.GetSetting("MaxClientBinBytesPerUser");
            if (!string.IsNullOrEmpty(tSetting))
                return TheCommonUtils.CLng(tSetting);
            return TheBaseAssets.MyServiceHostInfo != null && TheBaseAssets.MyServiceHostInfo.IsCloudService
                ? cdeDefaultCloudMaxClientBinBytesPerUser : 0;
        }

        /// <summary>
        /// If a resolved ClientBin path sits inside a per-user folder - the first level below ClientBin is a
        /// GUID, which is how the NMI user-data and scene writers name a user's own folder - returns the full
        /// path of that folder, otherwise null (a file in the ClientBin root or a shared folder is not capped).
        /// </summary>
        private static string cdeClientBinUserFolder(string pFullPath)
        {
            try
            {
                if (string.IsNullOrEmpty(pFullPath))
                    return null;
                string tClientBin = Path.GetFullPath(Path.Combine(TheBaseAssets.MyServiceHostInfo.ClientBinRootDirectory, "ClientBin"));
                var tComparison = cdeIsFileSystemCaseSensitive() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                string tPrefix = tClientBin + Path.DirectorySeparatorChar;
                if (!pFullPath.StartsWith(tPrefix, tComparison))
                    return null;
                string tRel = pFullPath.Substring(tPrefix.Length);
                int tSep = tRel.IndexOf(Path.DirectorySeparatorChar);
                if (tSep <= 0)
                    return null; // a file directly in the ClientBin root is not a per-user folder
                string tFirst = tRel.Substring(0, tSep);
                return Guid.TryParse(tFirst, out _) ? Path.Combine(tClientBin, tFirst) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// True when this node is configured to keep ClientBin read-only, so every write through the
        /// ClientBin chokepoint is refused. The value is read once at startup into a host-info property with
        /// an internal setter (set ClientBinReadOnly=true in config), so a plugin cannot change it at runtime.
        /// </summary>
        private static bool cdeIsClientBinWriteBlocked()
        {
            return TheBaseAssets.MyServiceHostInfo != null && TheBaseAssets.MyServiceHostInfo.ClientBinReadOnly;
        }

        static bool? _fileSystemCaseSensitive;
        internal static bool cdeIsFileSystemCaseSensitive()
        {
            if (_fileSystemCaseSensitive == null)
            {
                try
                {
                    var firstFile = Directory.EnumerateFiles(TheBaseAssets.MyServiceHostInfo.BaseDirectory).FirstOrDefault();
                    if (firstFile != null)
                    {
                        _fileSystemCaseSensitive = !(File.Exists(firstFile.ToLowerInvariant()) && File.Exists(firstFile.ToUpperInvariant()));
                        TheBaseAssets.MySYSLOG?.WriteToLog(2821, TSM.L(eDEBUG_LEVELS.ESSENTIALS) ? null : new TSM("TheCommonUtils", $"Filesystem case-sensitivity: {_fileSystemCaseSensitive}", eMsgLevel.l4_Message));
                    }
                    else
                    {
                        TheBaseAssets.MySYSLOG?.WriteToLog(2821, TSM.L(eDEBUG_LEVELS.OFF) ? null : new TSM("TheCommonUtils", "Filesystem case-sensitivity: Unable to determine - assuming case-insensitive.", eMsgLevel.l2_Warning));
                        _fileSystemCaseSensitive = false;
                    }
                }
                catch (Exception e)
                {
                    _fileSystemCaseSensitive = false;
                    TheBaseAssets.MySYSLOG?.WriteToLog(2821, TSM.L(eDEBUG_LEVELS.OFF) ? null : new TSM("TheCommonUtils", "Filesystem case-sensitivity: Unable to determine due to error - assuming case-insensitive.", eMsgLevel.l2_Warning, e.ToString()));
                }
            }
            return _fileSystemCaseSensitive.Value;
        }

#if CDE_GRAPHICS
        private static byte[] CreateImageThumbnail(byte[] byteArrayIn, float pWidth, float pHeight, System.Drawing.Imaging.ImageFormat pFormat)
        {
            try
            {
                MemoryStream ms = new MemoryStream(byteArrayIn);
                System.Drawing.Image imgToResize = System.Drawing.Image.FromStream(ms);

                int sourceWidth = imgToResize.Width;
                int sourceHeight = imgToResize.Height;
                float nPercentW = pWidth / sourceWidth;
                float nPercentH = pHeight / sourceHeight;
                float nPercent;
                if (nPercentH < nPercentW)
                    nPercent = nPercentH;
                else
                    nPercent = nPercentW;

                int destWidth = (int)(sourceWidth * nPercent);
                int destHeight = (int)(sourceHeight * nPercent);

                System.Drawing.Bitmap b = new System.Drawing.Bitmap(destWidth, destHeight);
                System.Drawing.Graphics g = System.Drawing.Graphics.FromImage((System.Drawing.Image)b);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;

                g.DrawImage(imgToResize, 0, 0, destWidth, destHeight);
                g.Dispose();

                ms = new MemoryStream();
                ((System.Drawing.Image)b).Save(ms, pFormat);
                b.Dispose();
                return ms.ToArray();
            }
            catch (Exception e)
            {
                TheBaseAssets.MySYSLOG.WriteToLog(454, TSM.L(eDEBUG_LEVELS.ESSENTIALS) ? null : new TSM(eEngineName.ContentService, "Error Creating Thumbnail", eMsgLevel.l1_Error, e.ToString()), true);
                return null;
            }
        }
#endif

        internal static bool cdeFileExists(string pName)
        {
            return File.Exists(pName);
        }
#endregion
    }
}
