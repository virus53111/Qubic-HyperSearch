// Fixed, verified release asset; no release page, no archive, no arbitrary redirect.
export const access='public';
export default function(req,res){
 if(req.method!=='GET')return res.status(405).json({error:'Method not allowed'});
 res.setHeader('Cache-Control','no-store');
 return res.redirect('https://github.com/virus53111/Qubic-HyperSearch/releases/download/qtc-v0.1.10/HyperSearchQuantus-Setup.exe',302);
}