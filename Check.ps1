$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.Application]::EnableVisualStyles()
$assembly=[Reflection.Assembly]::LoadFrom("$PSScriptRoot\SerialTool.exe")
function Read-Field($obj,$field){return ,$obj.GetType().GetField($field,[Reflection.BindingFlags]'Instance,NonPublic').GetValue($obj)}
$form=$assembly.CreateInstance('SerialToolWithBESLog.MainForm')
$form.StartPosition='Manual'
$form.Location=New-Object Drawing.Point(-10000,-10000)
$form.Show()
[Windows.Forms.Application]::DoEvents()
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
$form.GetType().GetMethod('MoveLibrary',$flags).Invoke($form,@($false))
$form.Size=New-Object Drawing.Size(1250,790)
foreach($n in 1,2,3,4,2){
 (Read-Field $form '_cbPortCount').SelectedIndex=$n-1
 [Windows.Forms.Application]::DoEvents()
 $panes=Read-Field $form '_panes'
 $p=$panes[0]
 $grid=Read-Field $form '_grid'
 $split=Read-Field $p '_split'
 Write-Output "$n panes=$($panes.Count) grid=$($grid.Size) last=$($panes[$n-1].Bounds) split=$($split.Size) scroll=$($grid.HorizontalScroll.Visible)"
 if($panes.Count -ne $n -or $split.Height -lt 80){throw 'layout'}
 if($grid.Parent.HorizontalScroll.Visible -or $grid.Parent.VerticalScroll.Visible){throw 'unnecessary scrollbars'}
}
$groups=Read-Field $form '_groups'
Write-Output $groups.Items
$groups.SelectedItem='BES 调试'
$flow=Read-Field $form '_quickFlow'
$flow.Controls[1].PerformClick()
$cmd=Read-Field $p '_tbCmd'
if($cmd.SelectedText -ne '{参数}'){throw "parameter selection $($cmd.Text)"}
$p.GetType().GetMethod('ProcessIncomingText',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($p,@("hello`nTRP_FIND`nhello`n"))
$p.GetType().GetMethod('FlushPendingLogs',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($p,@())
$p.ShowFind()
(Read-Field $p '_query').Text='hello'
$p.FindNext($false)
$p.FindNext($false)
$p.FindNext($true)
$log=Read-Field $p '_rtLog'
if($log.SelectedText -ne 'hello'){throw 'find'}
$p.GetType().GetMethod('EndFind',$flags).Invoke($p,@())
$request=[byte[]](85,170,2,1,1,1,0,0,0,255)
$p.GetType().GetMethod('BeginReply',$flags).Invoke($p,@($request,'查询'))
$decode=$p.GetType().GetMethod('DecodeIncoming',$flags)
$decode.Invoke($p,@($request,10))
if(!(Read-Field $p '_waiting')){throw 'echo counted as reply'}
$response=[byte[]](170,85,2,1,1,2,3,0,0,10,0,0)
$response[11]=$p.GetType().GetMethod('Checksum',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,(,$response))
$decode.Invoke($p,@([byte[]]($response[0]),1))
$decode.Invoke($p,@([byte[]]($response[1..11]),11))
if((Read-Field $p '_waiting') -or !(Read-Field $p '_reply')){throw 'missing split reply'}
$p.GetType().GetMethod('FlushPendingLogs',$flags).Invoke($p,@())
if(!$log.Text.Contains('AA 55 02 01 01 02 03 00 00 0A 00')){throw 'raw bytes lost'}
$p.GetType().GetMethod('BeginReply',$flags).Invoke($p,@($request,'查询'))
$p.GetType().GetField('_deadline',$flags).SetValue($p,[long]0)
$p.GetType().GetMethod('PollReply',$flags).Invoke($p,@())
if(!$log.Text.Contains('未收到匹配回包')){throw 'timeout'}
# Exercise the wake gate with the actual split response, without opening a port.
$wake=$p.GetType().GetField('WakeQuery',[Reflection.BindingFlags]'Static,NonPublic').GetValue($null)
$ack=[byte[]](0xaa,0x55,2,1,1,2,6,0,49,46,48,46,48,0,0x16)
$p.GetType().GetMethod('BeginReply',$flags).Invoke($p,@($wake,'唤醒'))
$p.GetType().GetField('_wakePending',$flags).SetValue($p,$true)
$bad=[byte[]]$ack.Clone()
$bad[14]=0
$decode.Invoke($p,@($bad,15))
if((Read-Field $p '_wakeConfirmed') -or !(Read-Field $p '_waiting')){throw 'bad CRC passed wake gate'}
$decode.Invoke($p,@([byte[]]($ack[0..4]),5))
$decode.Invoke($p,@([byte[]]($ack[5..14]),10))
if(!(Read-Field $p '_wakeConfirmed')){throw 'valid wake response ignored'}
$p.GetType().GetMethod('CancelWake',$flags).Invoke($p,@())
if((Read-Field $p '_wakePending') -or (Read-Field $p '_waiting') -or (Read-Field $p '_reply')){throw 'cancel left a reboot queued'}
$p.GetType().GetMethod('BeginReply',$flags).Invoke($p,@($wake,'唤醒'))
$p.GetType().GetField('_wakePending',$flags).SetValue($p,$true)
$p.GetType().GetField('_deadline',$flags).SetValue($p,[long]0)
$p.GetType().GetMethod('PollReply',$flags).Invoke($p,@())
if((Read-Field $p '_wakePending') -or !$log.Text.Contains('唤醒失败，未发送软重启')){throw 'wake timeout'}
$parse=$p.GetType().GetMethod('ParseHex',[Reflection.BindingFlags]'Static,NonPublic')
if([BitConverter]::ToString($parse.Invoke($null,@('0xaa 55,1234'))) -ne 'AA-55-12-34'){throw 'hex'}
$tabs=Read-Field $form '_tabs'
$tabs.SelectedIndex=2
[Windows.Forms.Application]::DoEvents()
$rows=Read-Field $form '_rows'
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
$serialized=$form.GetType().GetMethod('SerializeRows',$flags).Invoke($form,@())
if(!$serialized.Contains('读电量|@hex 55 AA 02 02 01 01 00 00 71') -or !$serialized.Contains('帮助|help') -or !$serialized.Contains('通信测试|@text AT')){throw 'mode roundtrip'}
$rows.Rows[0].Cells[0].Value=$true
$rows.Rows[0].Cells[4].Value='5'
$rows.Rows[1].Cells[0].Value=$true
$items=$form.GetType().GetMethod('SelectedBatch',$flags).Invoke($form,@())
if($items.Count -ne 2 -or $items[0].Body -ne 'version'){throw 'order'}
(Read-Field $form '_search').Text='help'
$items=$form.GetType().GetMethod('SelectedBatch',$flags).Invoke($form,@())
if($items.Count -ne 1 -or $items[0].Body -ne 'help'){throw 'filter'}
(Read-Field $form '_search').Clear()
$form.GetType().GetMethod('ToggleLibrary',$flags).Invoke($form,@())
[Windows.Forms.Application]::DoEvents()
if(!$rows.Visible -or !$p.Visible){throw 'side view'}
Write-Output "table=$($rows.Size) monitor=$($grid.Parent.Size)"
$form.GetType().GetMethod('ToggleLibrary',$flags).Invoke($form,@())
if($tabs.SelectedIndex -ne 2 -or !$rows.Columns['group'].Visible){throw 'expand'}
$rows.Rows[0].Cells[5].Value='275'
$txt=$form.GetType().GetMethod('SerializeRows',$flags).Invoke($form,@())
$parsed=$assembly.GetType('SerialToolWithBESLog.Shortcut').GetMethod('Parse').Invoke($null,@($txt))
if($parsed[0].Delay -ne 275 -or $parsed[0].Order -ne 5 -or !$parsed[0].Selected -or $parsed.Count -ne $rows.Rows.Count){throw 'metadata roundtrip'}
$form.GetType().GetField('_batch',$flags).SetValue($form,$items)
$form.GetType().GetField('_output',$flags).SetValue($form,$p)
$form.GetType().GetMethod('SendStep',$flags).Invoke($form,@())
if($null -ne (Read-Field $form '_batch') -or (Read-Field $form '_timer').Enabled){throw 'disconnected target'}
$form.GetType().GetMethod('ToggleLibrary',$flags).Invoke($form,@())
$form.WindowState='Normal'
foreach($width in 1440,1024,860,1250) {
 $form.Size=New-Object Drawing.Size($width,760)
 [Windows.Forms.Application]::DoEvents()
 Write-Output "width=$width actual=$($form.ClientSize) table=$($rows.Size) monitor=$($grid.Parent.Size)"
 if($grid.Parent.Width -lt 395 -or $rows.Width -lt 380){throw 'side width'}
 foreach($field in '_btnOpen','_btnPause','_btnClear','_btnOpenFile','_btnSend'){
  $button=Read-Field $p $field
  $size=[Windows.Forms.TextRenderer]::MeasureText($button.Text,$button.Font)
  if($size.Width -gt $button.Width -or $size.Height -gt $button.Height -or $button.Bottom -gt $button.Parent.Height){throw "clipped $field $size"}
 }
 if($rows.RowTemplate.Height -lt $rows.Font.Height+6 -or $rows.Columns['send'].Width -lt 120){throw 'command labels'}
}
$bmp=New-Object Drawing.Bitmap($form.Width,$form.Height)
$form.DrawToBitmap($bmp,(New-Object Drawing.Rectangle(0,0,$form.Width,$form.Height)))
$bmp.Save("$PSScriptRoot\check.png")
$bmp.Dispose()
$form.Dispose()
Write-Output 'PASS'

