const net=require('net'),fs=require('fs'),cp=require('child_process');
const files=new Map();
const server=net.createServer(ctrl=>{
  ctrl.setEncoding('utf8');let input='',passive,channel;
  const say=s=>ctrl.write(s+'\r\n');
  say('220 FlexPicture bench');
  ctrl.on('data',bytes=>{input+=bytes;let i;
    while((i=input.indexOf('\n'))>=0){let line=input.slice(0,i).trim();input=input.slice(i+1);
      const [cmd,...parts]=line.split(' '), arg=parts.join(' ');
      if(cmd==='USER')say('331 Password');else if(cmd==='PASS')say('230 Logged in');
      else if(cmd==='PWD')say('257 "/"');else if(cmd==='SYST')say('215 UNIX Type: L8');
      else if(cmd==='TYPE'||cmd==='OPTS')say('200 OK');else if(cmd==='CWD')say('250 OK');
      else if(cmd==='PASV'){passive=net.createServer();channel=new Promise(r=>passive.once('connection',r));
        passive.listen(0,'127.0.0.1',()=>{const p=passive.address().port;say('227 Entering Passive Mode (127,0,0,1,'+(p>>8)+','+(p&255)+')')});}
      else if(cmd==='DELE'){if(files.delete(arg))say('250 deleted');else say('550 missing');}
      else if(cmd==='NLST'){say('150 listing');channel.then(sock=>{passive.close();sock.end([...files.keys(),'unrelated.jpg'].join('\r\n')+'\r\n');sock.once('close',()=>say('226 Complete'));});}
      else if(cmd==='STOR'||cmd==='RETR'){say('150 Data');channel.then(sock=>{passive.close();if(cmd==='STOR'){
        const chunks=[];sock.on('data',v=>chunks.push(v));sock.on('end',()=>{files.set(arg,Buffer.concat(chunks));sock.end();say('226 Complete')});
        }else{sock.end(files.get(arg));sock.once('close',()=>say('226 Complete'))}
      });}else if(cmd==='QUIT'){say('221 Bye');ctrl.end();}else say('502 unsupported');
    }
  })
});
server.listen(0,'127.0.0.1',()=>{
 let child=cp.spawn(process.argv[2],['--bench-test',process.argv[3]],{env:{...process.env,FLEXPICTURE_TEST_FTP_PORT:String(server.address().port)},windowsHide:true});
 child.once('exit',code=>{console.log('Bench exit',code,'FTP uploads:',files.size);process.exit(code|| (files.size===1 && [...files.keys()][0].endsWith('.bin')?0:1))})
})
