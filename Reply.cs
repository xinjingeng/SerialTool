using System;
using System.Drawing;
using System.Text;
using System.Collections.Generic;

namespace SerialToolWithBESLog
{
    public partial class SerialPortPane
    {
        internal event Action<SerialPortPane,string,bool> Feedback;
        private readonly List<byte> _frame = new List<byte>();
        private volatile bool _waiting;
        private byte[] _request;
        private string _requestName, _reply;
        private long _deadline, _partialDeadline, _retryAt;
        private static readonly byte[] WakeQuery={0x55,0xaa,2,1,1,1,0,0,0,0xff};
        private static readonly byte[] SoftReboot={0x55,0xaa,2,0x0b,1,1,0,0,0x82};
        private bool _wakePending, _wakeConfirmed;
        private long _rebootGuard;
        internal bool Waking { get { return _wakePending; } }
        internal void CancelWake()
        {
            if(_wakePending) { ResetReply(); NotifySend("已取消，未发送软重启",false); }
        }
        private bool PrepareReboot()
        {
            _chkAuto.Checked=false;
            if(_wakePending || DateTime.UtcNow.Ticks<_rebootGuard) {
                NotifySend("软重启处理中，请勿重复点击",false);
                return false;
            }
            BeginReply(WakeQuery,"唤醒设备");
            _wakePending=true;
            _port.Write(WakeQuery,0,WakeQuery.Length);
            _sent+=WakeQuery.Length;
            WriteTxLog("软重启前查询  "+BitConverter.ToString(WakeQuery).Replace('-',' '));
            NotifySend("正在唤醒设备，确认通信后发送一次软重启",false);
            return true;
        }
        private void CompleteWake(bool ok)
        {
            _wakePending=false;
            if(!ok || !IsOpen) {
                NotifySend("未确认设备在线，未发送软重启",true);
                AppendSystemMessage("唤醒失败，未发送软重启");
                return;
            }
            BeginReply(SoftReboot,"软重启");
            _rebootGuard=DateTime.UtcNow.AddSeconds(5).Ticks;
            try {
                _port.Write(SoftReboot,0,SoftReboot.Length);
                _sent+=SoftReboot.Length;
                WriteTxLog(BitConverter.ToString(SoftReboot).Replace('-',' '));
                NotifySend("软重启已发送一次，等待应答",false);
            } catch(Exception ex) {
                ResetReply(); NotifySend(ex.Message,true); AppendSystemMessage(ex.Message);
            }
        }
        private static bool IsVersionRead(byte[] p)
        {
            return p!=null && p.Length==10 && p[0]==0x55 && p[1]==0xaa && p[2]==2 &&
                p[3]==1 && p[4]==1 && p[5]==1 && p[6]==0 && p[7]==0 &&
                p[8]<=1 && Checksum(p)==p[9];
        }

        private void NotifySend(string text,bool error)
        {
            if(Feedback!=null) Feedback(this,text,error);
        }
        private void ResetReply()
        {
            lock(_readLock) {
                _frame.Clear(); _waiting=false; _request=null; _reply=null; _retryAt=0;
                _wakePending=_wakeConfirmed=false;
            }
        }
        private void BeginReply(byte[] bytes,string name)
        {
            lock(_readLock) {
                _reply=null;
                _wakeConfirmed=false;
                _waiting=bytes.Length>=9 && bytes[0]==0x55 && bytes[1]==0xaa;
                _request=_waiting ? bytes : null;
                _requestName=name;
                _deadline=DateTime.UtcNow.AddSeconds(2).Ticks;
                // A sleeping D3200 can miss the start of the first frame while enabling UART.
                _retryAt=IsVersionRead(_request) ? DateTime.UtcNow.AddMilliseconds(110).Ticks : 0;
            }
        }
        private static byte Checksum(byte[] frame)
        {
            int crc=0;
            for(int i=0;i<frame.Length-1;i++) {
                crc^=frame[i];
                for(int bit=0;bit<8;bit++) crc=(crc>>1)^((crc&1)==0?0:0x8c);
            }
            return (byte)crc;
        }
        private void DecodeText(byte[] data,int offset,int count)
        {
            if(count==0) return;
            var chars=new char[count+2];
            int n=_decoder.GetChars(data,offset,count,chars,0,false);
            ProcessIncomingText(new string(chars,0,n).Replace("\0",""));
        }
        // Preserve byte boundaries before UTF-8 decoding, including headers split across reads.
        private void DecodeIncoming(byte[] data,int count)
        {
            int start=0;
            for(int i=0;i<count;i++) {
                byte b=data[i];
                if(_frame.Count==0) {
                    if(b!=0x55 && b!=0xaa) continue;
                    if(i+1<count && data[i+1]!=(b==0x55?0xaa:0x55)) continue;
                    DecodeText(data,start,i-start);
                } else if(_frame.Count==1 && b!=(_frame[0]==0x55?0xaa:0x55)) {
                    DecodeText(_frame.ToArray(),0,1);
                    _frame.Clear(); start=i; i--; continue;
                }
                _frame.Add(b);
                start=i+1;
                if(_frame.Count<8) continue;
                int length=9+_frame[6]+256*_frame[7];
                if(length>4096) { LogBytes(_frame.ToArray(),"长度异常"); _frame.Clear(); continue; }
                if(_frame.Count<length) continue;
                byte[] frame=_frame.ToArray();
                _frame.Clear();
                bool valid=Checksum(frame)==frame[frame.Length-1];
                LogBytes(frame,valid?"":"CRC 异常");
                if(valid && _waiting && frame[2]==_request[2] && frame[3]==_request[3] &&
                   frame[4]==_request[4] && frame[5]!=_request[5]) {
                    _waiting=false;
                    _reply=_requestName+"   已收到 "+frame.Length+" 字节   "+BitConverter.ToString(frame,0,Math.Min(frame.Length,16)).Replace('-',' ');
                    if(IsVersionRead(_request) && frame[5]==2 && frame.Length==15) {
                        string version=Encoding.ASCII.GetString(frame,8,6).TrimEnd('\0',' ');
                        if(version.Length>0 && System.Text.RegularExpressions.Regex.IsMatch(version,@"^[0-9A-Za-z._-]+$")) {
                            _reply=(_request[8]==0?"软件版本  ":"硬件版本  ")+version;
                            _wakeConfirmed=frame[0]==0xaa && frame[1]==0x55 && _request==WakeQuery;
                        }
                    }
                    if(_request==SoftReboot && frame[5]==2 && frame.Length==10)
                        _reply=frame[8]==0 ? "设备已确认软重启" : "软重启返回状态 "+frame[8];
                }
            }
            DecodeText(data,start,count-start);
            if(_frame.Count>0) _partialDeadline=DateTime.UtcNow.AddMilliseconds(250).Ticks;
        }
        private void LogBytes(byte[] bytes,string note)
        {
            lock(_rxLock) {
                if(_lineCarry.Length!=0) ProcessIncomingText("\n");
                ProcessIncomingText("[RX HEX] "+BitConverter.ToString(bytes).Replace('-',' ')+" "+note+"\n");
            }
        }
        private void PollReply()
        {
            string result=null;
            byte[] retry=null;
            bool failed=false, wakeOk=false;
            lock(_readLock) {
                long now=DateTime.UtcNow.Ticks;
                if(_frame.Count>0 && now>=_partialDeadline) {
                    if(_frame.Count==1) DecodeText(_frame.ToArray(),0,1);
                    else LogBytes(_frame.ToArray(),"不完整");
                    _frame.Clear();
                }
                if(_reply!=null) { result=_reply; _reply=null; wakeOk=_wakeConfirmed && now<_deadline; }
                else if(_waiting && now>=_deadline) {
                    _waiting=false; failed=true;
                    result=_requestName+"   2 秒未收到匹配回包，请核对指令口和波特率";
                }
                else if(_waiting && _retryAt!=0 && now>=_retryAt && IsOpen) {
                    retry=_request; _retryAt=0;
                }
            }
            if(retry!=null && _waiting) {
                try {
                    _port.Write(retry,0,retry.Length);
                    _sent+=retry.Length;
                    WriteTxLog("重试  "+BitConverter.ToString(retry).Replace('-',' '));
                } catch(Exception ex) { ResetReply(); NotifySend(ex.Message,true); AppendSystemMessage(ex.Message); }
            }
            if(result==null) return;
            if(_wakePending) { CompleteWake(wakeOk); return; }
            if(_request==SoftReboot && failed) result="软重启已发送，未收到确认，未重复发送";
            NotifySend(result,failed);
            if(failed || _request==SoftReboot || result.StartsWith("软件版本") || result.StartsWith("硬件版本")) AppendSystemMessage(result);
        }
    }
}
