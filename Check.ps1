param([string]$Exe="$PSScriptRoot\SerialTool.exe")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.Application]::EnableVisualStyles()
$assembly=[Reflection.Assembly]::LoadFrom($Exe)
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
 $layoutBtn=Read-Field $form '_btnLayout'
 Write-Output "$n panes=$($panes.Count) grid=$($grid.Size) last=$($panes[$n-1].Bounds) split=$($split.Size) scroll=$($grid.HorizontalScroll.Visible) layoutBtn=$($layoutBtn.Visible):$($layoutBtn.Text)"
 if($panes.Count -ne $n -or $split.Height -lt 80){throw 'layout'}
 if($layoutBtn.Visible -ne ($n -gt 1)){throw "layout button visibility for $n"}
 if($grid.Parent.HorizontalScroll.Visible -or $grid.Parent.VerticalScroll.Visible){throw 'unnecessary scrollbars'}
}
$setLayout=$form.GetType().GetMethod('SetLayoutMode',$flags)
$layoutEnum=$form.GetType().GetNestedType('PaneLayoutMode',$flags)
$setLayout.Invoke($form,@([Enum]::Parse($layoutEnum,'Vertical')))
[Windows.Forms.Application]::DoEvents()
if($grid.ColumnCount -ne 1 -or $grid.RowCount -ne 2){throw '2-pane vertical layout'}
$setLayout.Invoke($form,@([Enum]::Parse($layoutEnum,'Horizontal')))
[Windows.Forms.Application]::DoEvents()
if($grid.ColumnCount -ne 2 -or $grid.RowCount -ne 1){throw '2-pane horizontal layout'}
$beforeW=$panes[0].Width
$grid.DragDividerBy(0,-1,120,0)
[Windows.Forms.Application]::DoEvents()
if($panes[0].Width -le $beforeW + 80){throw "drag horizontal divider failed: $beforeW -> $($panes[0].Width)"}
$setLayout.Invoke($form,@([Enum]::Parse($layoutEnum,'Vertical')))
[Windows.Forms.Application]::DoEvents()
$setLayout.Invoke($form,@([Enum]::Parse($layoutEnum,'Horizontal')))
[Windows.Forms.Application]::DoEvents()
if($panes[0].Width -le $beforeW + 80){throw 'custom proportions not preserved'}
$form.GetType().GetMethod('ResetCurrentGridWeights',$flags).Invoke($form,@())
[Windows.Forms.Application]::DoEvents()
if([Math]::Abs($panes[0].Width - $panes[1].Width) -gt 4){throw 'reset proportions failed'}
$form.GetType().GetMethod('MoveLibrary',$flags).Invoke($form,@($true))
[Windows.Forms.Application]::DoEvents()
if($grid.ColumnCount -ne 2){throw 'manual horizontal layout overridden by sidebar'}
$setLayout.Invoke($form,@([Enum]::Parse($layoutEnum,'Auto')))
[Windows.Forms.Application]::DoEvents()
if($grid.ColumnCount -ne 1){throw 'auto layout did not follow sidebar'}
$form.GetType().GetMethod('MoveLibrary',$flags).Invoke($form,@($false))
(Read-Field $form '_cbPortCount').SelectedIndex=2
[Windows.Forms.Application]::DoEvents()
$panes=Read-Field $form '_panes'
$setLayout.Invoke($form,@([Enum]::Parse($layoutEnum,'Grid')))
[Windows.Forms.Application]::DoEvents()
if($grid.ColumnCount -ne 2 -or $grid.RowCount -ne 2 -or $grid.GetColumnSpan($panes[2]) -ne 2){throw '3-pane grid layout'}
$setLayout.Invoke($form,@([Enum]::Parse($layoutEnum,'MasterLeft')))
[Windows.Forms.Application]::DoEvents()
if($grid.ColumnCount -ne 2 -or $grid.RowCount -ne 2 -or $grid.GetRowSpan($panes[0]) -ne 2){throw '3-pane master-left layout'}
$setLayout.Invoke($form,@([Enum]::Parse($layoutEnum,'Auto')))
(Read-Field $form '_cbPortCount').SelectedIndex=1
[Windows.Forms.Application]::DoEvents()
$panes=Read-Field $form '_panes'
$p=$panes[0]
$chkKey=Read-Field $form '_chkShowKey'
$btnKey0=Read-Field $panes[0] '_btnKeyword'
$btnKey0.PerformClick()
[Windows.Forms.Application]::DoEvents()
if($panes[0].IsKeywordPanelVisible -or !$panes[1].IsKeywordPanelVisible -or $chkKey.CheckState -ne [Windows.Forms.CheckState]::Indeterminate){throw 'per-pane keyword toggle failed'}
$btnKey0.PerformClick()
[Windows.Forms.Application]::DoEvents()
if(!$panes[0].IsKeywordPanelVisible -or $chkKey.CheckState -ne [Windows.Forms.CheckState]::Checked){throw 'per-pane keyword restore failed'}
$quickBar=Read-Field $form '_quickBarContainer'
if($quickBar.Visible){throw 'quick bar should be hidden by default'}
(Read-Field $form '_chkShowQuick').Checked=$true
[Windows.Forms.Application]::DoEvents()
$groups=Read-Field $form '_groups'
Write-Output $groups.Items
$groups.SelectedItem='BES 调试'
$flow=Read-Field $form '_quickFlow'
$flow.Controls[1].PerformClick()
$cmd=Read-Field $p '_tbCmd'
if($cmd.SelectedText -ne '{参数}'){throw "parameter selection $($cmd.Text)"}
(Read-Field $form '_chkShowQuick').Checked=$false
$logFileName=$p.GetType().GetMethod('LogPath',$flags).Invoke($p,@('COM7',$false))
$keyLogFileName=$p.GetType().GetMethod('LogPath',$flags).Invoke($p,@('COM7',$true))
if(!$logFileName.EndsWith('serialLogA_Left_COM7.txt') -or !$keyLogFileName.EndsWith('serialLogA_Left_KeyWordLog_COM7.txt')){throw "log filename failed: $logFileName / $keyLogFileName"}
$activeHint=Read-Field $form '_lblActiveHint'
if(!$activeHint.Text.Contains('日志大小')){throw "active hint missing log size: $($activeHint.Text)"}
$tmpRaw=Join-Path $env:TEMP 'serialtool_check_raw.txt'
$tmpKey=Join-Path $env:TEMP 'serialtool_check_key.txt'
[IO.File]::WriteAllText($tmpRaw,'test raw log')
[IO.File]::WriteAllText($tmpKey,'test key log')
$p.GetType().GetProperty('CurrentLogFile').SetValue($p,$tmpRaw,$null)
$p.GetType().GetProperty('CurrentKeyLogFile').SetValue($p,$tmpKey,$null)
(Read-Field $p '_btnDeleteLog').PerformClick()
[Windows.Forms.Application]::DoEvents()
if(([IO.File]::Exists($tmpRaw) -and (Get-Item $tmpRaw).Length -gt 0) -or ([IO.File]::Exists($tmpKey) -and (Get-Item $tmpKey).Length -gt 0) -or $p.LogFileBytes -ne 0){throw 'delete log files failed'}
(Read-Field $p '_tbKeywords').Text="TRP_FIND"
$p.UpdatePaneKeywords($false)
$p.GetType().GetMethod('ProcessIncomingText',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($p,@("hello`nTRP_FIND`nhello`n"))
$p.GetType().GetMethod('FlushPendingLogs',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($p,@())
if(!(Read-Field $p '_rtKey').Text.Contains('TRP_FIND')){throw 'pane keyword match failed'}
if((Read-Field $p '_rtLog').Text -notmatch '\[\d{2}:\d{2}:\d{2}:\d{3}\]hello'){throw 'timestamp prefix format failed'}
$panes[1].GetType().GetMethod('ProcessIncomingText',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($panes[1],@("hello`nTRP_FIND`n"))
$panes[1].GetType().GetMethod('FlushPendingLogs',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($panes[1],@())
if((Read-Field $panes[1] '_rtKey').Text.Contains('TRP_FIND')){throw 'pane keywords leaked across panes'}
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
$side=Read-Field $form '_side'
if($tabs.TabPages.Count -ne 2){throw 'expected 2 tabs'}
$tabs.SelectedIndex=1
[Windows.Forms.Application]::DoEvents()
if($tabs.SelectedIndex -ne 0 -or !$side.Visible){throw 'library tab should open side panel'}
$tabs.SelectedIndex=1
[Windows.Forms.Application]::DoEvents()
if($tabs.SelectedIndex -ne 0 -or $side.Visible){throw 'library tab should close side panel'}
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
if($tabs.SelectedIndex -ne 1 -or !$rows.Columns['group'].Visible){throw 'expand'}
$rows.Rows[0].Cells[5].Value='275'
$txt=$form.GetType().GetMethod('SerializeRows',$flags).Invoke($form,@())
$parsed=$assembly.GetType('SerialToolWithBESLog.Shortcut').GetMethod('Parse').Invoke($null,@($txt))
if($parsed[0].Delay -ne 275 -or $parsed[0].Order -ne 5 -or !$parsed[0].Selected -or $parsed.Count -ne $rows.Rows.Count){throw 'metadata roundtrip'}
$importer=$assembly.GetType('SerialToolWithBESLog.CommandImporter').GetMethod('ImportText')
$sscom=$importer.Invoke($null,@("[SSCOM]`r`nN1=H,55 AA 01,读版本`r`nN2=A,AT+GMR,查固件",'.ini','SSCOM',0))
if($sscom.Count -ne 2 -or $sscom[0].Hex -ne $true -or $sscom[0].Label -ne '读版本' -or $sscom[1].Hex -ne $false){throw 'sscom ini import'}
$sscomPair=$importer.Invoke($null,@("[SSCOM]`r`nN1=A,读软件版本,1000`r`nN2=H,55 AA 02 01 01 01 00 00 00 FF`r`nN3=A,读电量,1000`r`nN4=H,55 AA 02 02 01 01 00 00 71`r`nN5=A,配对,1000",'.ini','SSCOM',0))
if($sscomPair.Count -ne 2 -or $sscomPair[0].Label -ne '读软件版本' -or $sscomPair[0].Body -ne '55 AA 02 01 01 01 00 00 00 FF' -or $sscomPair[0].Hex -ne $true -or $sscomPair[1].Label -ne '读电量'){throw 'sscom paired import'}
$csv=$importer.Invoke($null,@("名称,指令,HEX,分组,延时`r`n读电量,55 AA 02 02,true,电源,300`r`n通信,AT,false,基础,100",'.csv','表格',0))
if($csv.Count -ne 2 -or $csv[0].Group -ne '电源' -or $csv[0].Delay -ne 300 -or $csv[1].Body -ne 'AT'){throw 'csv import'}
$json=$importer.Invoke($null,@('[{"name":"测试","cmd":"AT","hex":false,"group":"JSON组","delay":500}]','.json','JSON',0))
if($json.Count -ne 1 -or $json[0].Group -ne 'JSON组' -or $json[0].Delay -ne 500){throw 'json import'}
$plain=$importer.Invoke($null,@("AT`r`n版本`tAT+CGMR`r`n读参|@hex 55 AA",'.dat','任意',0))
if($plain.Count -ne 3 -or $plain[2].Hex -ne $true){throw 'generic import'}
$btnMulti=Read-Field $form '_btnMultiSelect'
$btnDel=Read-Field $form '_btnDeleteSelected'
if($rows.Columns['use'].Visible -or $btnDel.Enabled){throw 'initial multi-select state'}
$btnMulti.PerformClick()
[Windows.Forms.Application]::DoEvents()
if(!$rows.Columns['use'].Visible -or !$btnDel.Enabled){throw 'multi-select should show checkboxes and enable delete for checked rows'}
$beforeRows=$rows.Rows.Count
$form.GetType().GetMethod('DeleteSelectedRows',$flags).Invoke($form,@($false))
[Windows.Forms.Application]::DoEvents()
if($rows.Rows.Count -ne $beforeRows - 2 -or $btnDel.Enabled){throw 'batch delete failed or delete button stayed enabled'}
$btnMulti.PerformClick()
[Windows.Forms.Application]::DoEvents()
if($rows.Columns['use'].Visible){throw 'multi-select hide failed'}
$rows.CurrentCell=$rows.Rows[1].Cells[2]
$anchor=$rows.Rows[1].Cells[3].Value
$addAt=$form.GetType().GetMethod('AddNewAt',$flags)
$addAt.Invoke($form,@($false))
if($rows.Rows[1].Cells[3].Value -ne '新指令' -or $rows.Rows[2].Cells[3].Value -ne $anchor){throw 'insert above failed'}
$rows.CurrentCell=$rows.Rows[2].Cells[2]
$addAt.Invoke($form,@($true))
if($rows.Rows[3].Cells[3].Value -ne '新指令' -or $rows.Rows[2].Cells[3].Value -ne $anchor){throw 'insert below failed'}
$rows.Rows.RemoveAt(3)
$rows.Rows.RemoveAt(1)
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
 foreach($field in '_btnOpen','_btnPause','_btnClear','_btnOpenFile','_btnKeyword','_btnDeleteLog','_btnSend'){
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

