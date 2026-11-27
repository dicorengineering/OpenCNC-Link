# Mazatrol Matrix Nexus HD I/O setup

Use OpenCNC Link 0.1.15 and a Windows network folder that the Matrix Nexus can read and write. OpenCNC Link puts program files in the folder. The Mazak's **DATA I/O** screen loads them into CNC memory and exports programs back to the same folder. Every shop PC can use the same share with its own authorized Windows credentials. This profile uses Windows file sharing and needs no Waveshare, broker, COM port, or FTP settings.

## 1. Set up the shared folder

If the Mazak already exchanges programs through a network folder, reuse that folder and check which subfolder the control uses. Otherwise, set up this example on an always-on shop PC or file server that both the Mazak and the operator PCs can reach over Ethernet. `SHOP-SERVER` is an example host name.

1. On the host, create `C:\CNC\MAZAK` and a subfolder named `TRANSFER`.
2. In File Explorer, right-click `MAZAK` and choose **Show more options → Give access to → Specific people**. Add the account used by the control and the accounts or group for the operator PCs. Set **Read/Write** for accounts that will export or send files and click **Share**. On a managed file server, have the share and folder permissions grant the same access. If sharing is off on a Windows 11 host, go to **Settings → Network & internet → Advanced network settings → Advanced sharing settings** and enable **File and printer sharing** under **Private networks** for the trusted shop network.
3. From another shop PC, open `\\SHOP-SERVER\MAZAK\TRANSFER` in File Explorer using the account that will run OpenCNC Link. Confirm you can create and remove a test file there. Repeat the access check on each PC that will send. If prompted to sign in with an account local to the host, use `SHOP-SERVER\username` and the account password.

[Microsoft's Windows file-sharing instructions](https://support.microsoft.com/en-us/windows/file-sharing-over-a-network-in-windows-b58704b2-f53a-4b82-7bc1-80f9994725bf)

## 2. Set up the Matrix Nexus control

1. Open the **DATA I/O** screen on the pendant. Press **HARD DISK**, then open **Setup → HD I/O Folder** on the screen's menu bar. Enter `\\SHOP-SERVER\MAZAK` or select it with **Browse**, then confirm with **OK**. The control's Windows session needs access to the share. If Windows prompts for credentials, use the authorized share account.
2. Press **DIR. SELECT**, enter `TRANSFER`, and press the physical **INPUT** key. The control combines the base folder and the selected subfolder. In this example it reads and writes `\\SHOP-SERVER\MAZAK\TRANSFER`. When sending to a different subfolder later, select that subfolder at the control before listing or loading files.
3. Test access from the control first. In **DATA I/O → HARD DISK**, select **NC → HD SAVE**. In the **NC** program area, select one known program by its work number, then press the on-screen **START** soft key. Confirm the export appears in `TRANSFER` in File Explorer. Use an empty folder for the first export so the control has no other files in that folder to overwrite.

If the exchange folder is already shared from the CNC itself, leave the control pointed at its working local **HD I/O Folder**. Use the network path to that same folder and selected subfolder on the operator PCs. Menu labels and available network options vary by control revision.

[Mazak Matrix operating manual, section 9-1-3, pages 9-6 through 9-10](https://www.scribd.com/document/461176034/Operacion-CNC-MAZAK)

## 3. Set up OpenCNC Link on each PC

1. Click **+ Add** and select **Mazatrol Matrix Nexus · HD I/O folder** under the connection type.
2. Set **Mazak HD I/O folder** to `\\SHOP-SERVER\MAZAK\TRANSFER`. To browse and choose among multiple subfolders, enter `\\SHOP-SERVER\MAZAK` instead. Start with the `TRANSFER` path for the first test so the app and control open the same directory.
3. Under **Program extensions, comma separated**, include the extension of the successful control export and the extension produced by your Mazak CAM post. For example, use `.eia,.nc` if those are the extensions confirmed on your machine. Keep existing Mazatrol conversational exports in their original format and name. OpenCNC Link transfers the original file bytes when you send without editing. Only readable text files can be previewed.
4. Save the profile and click **Connect**. The exported file should appear under **Program & transfer**. Choose **Save to PC** to verify that the operator can retrieve a copy.

## 4. Send a program and load it into CNC memory

1. In OpenCNC Link, choose a known-good Mazak program with an unused work number. Click **Send program**, select the same folder the control is using, and confirm **Send to this folder**. When the app reports success, the file is in the exchange folder.
2. On the Mazak, go to **DATA I/O → HARD DISK**. Check **DIR. SELECT**, then choose **HD CONTENT → START** to list the work numbers in that folder.
3. Choose **NC ← HD LOAD**, select the work number in the **HARD DISK** program area, and press the **START** soft key in **DATA I/O**. Verify that the expected work number now appears in the **NC** program area. This completes the transfer into CNC memory.

To send a program back to a PC, use **NC → HD SAVE** as in the first test. In OpenCNC Link, open the matching folder, click **Refresh**, select the exported program, and choose **Save to PC**.

[Mazak Matrix operating manual, section 9-1-3](https://www.scribd.com/document/461176034/Operacion-CNC-MAZAK)

## If the test fails

| Symptom | Check |
| --- | --- |
| The shop PC cannot open the UNC path | Check the host and share names, network access, and both share and folder permissions. OpenCNC Link uses the PC's Windows session for access. |
| The PC can use the share but the control cannot | Check the control's Ethernet connection, the credentials in its Windows session, and which SMB versions and authentication the control supports. If the control requires legacy SMB, use the shop's approved isolated file share or ask its administrator to provide a compatible endpoint. |
| The file is in the share but missing in OpenCNC Link | Verify **Mazak HD I/O folder**, the subfolder you opened, and the profile's **Program extensions**. |
| The file is in the share but missing from **HD CONTENT** | Compare the active base folder and **DIR. SELECT** against the path in File Explorer. Compare the file's name and format against a successful export from that control. The app's extension list only filters files in the app. |
| The work number appears but the control rejects the load | Check for a duplicate work number in CNC memory and confirm that the post or Mazatrol export matches this control. Test with an unused work number. |

The OpenCNC Link folder-copy workflow has been verified with a local test folder. Verify the first import and export on the installed Matrix Nexus and shop share. [Microsoft SMB troubleshooting guidance](https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/troubleshoot-smb-guidance)
