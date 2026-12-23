import AppKit

// 独立离屏排版。传入的图片均为游戏内已校验的局部回执，不访问桌面或游戏。
struct Entry:Decodable {
 let title,cost:String
 let lines,pictures,pair:[String]
}
struct Report:Decodable {
 let title,state,kind,clock,footer:String
 let totals:[String]
 let cards:[Entry]
}
let doc=try JSONDecoder().decode(Report.self,from:FileHandle.standardInput.readDataToEndOfFile())
func wrap(_ str:String,_ maxWidth:CGFloat)->[String] {
 var lines:[String]=[], part=""
 for ch in str {
   let next=part+String(ch)
   if (next as NSString).size(withAttributes:[.font:NSFont.systemFont(ofSize:16,weight:.medium)]).width>maxWidth {
     lines.append(part);part=""
   }
   part.append(ch)
 }
 if !part.isEmpty {lines.append(part)}
 return lines
}
struct Photo {
 let path:String
 let x,y,w,h:CGFloat
}
struct Layout {
 let data:Entry
 var text:[String]=[]
 var photos:[Photo]=[]
 var height:CGFloat=49
 var arrow:CGFloat=0
 init(_ entry:Entry) {
    data=entry
    let blessing=entry.pictures.first?.hasSuffix("-blessing.jpg")==true
    for str in entry.lines {text+=wrap(str,blessing ? 321:465)}
    height+=CGFloat(text.count)*24+11
    if blessing {
        height=max(height,130)
        photos.append(Photo(path:entry.pictures[0],x:396,y:14,w:94,h:102))
        return
    }
    var pictures=entry.pictures
    if let pot=pictures.first, pot.hasSuffix("-pot.jpg") {
       photos.append(Photo(path:pot,x:35,y:height,w:106,h:99))
       pictures.removeFirst()
       if let love=pictures.first,love.hasSuffix("-love.jpg") {
         photos.append(Photo(path:love,x:153,y:height+11,w:352,h:80))
         pictures.removeFirst()
       }
       height+=111
    }
    if entry.pair.count==2 {
       arrow=height+26
       photos.append(Photo(path:entry.pair[0],x:64,y:height,w:158,h:52))
       photos.append(Photo(path:entry.pair[1],x:318,y:height,w:158,h:52))
       height+=66
    }
    for path in pictures {
       guard let image=NSImage(contentsOfFile:path) else {continue}
       let ratio=image.size.width/image.size.height
       let maxH:CGFloat=path.hasSuffix("-dispatch.jpg") ? 285 : path.hasSuffix("-progress.jpg") ? 86 : 192
       let width=min(470,ratio*maxH)
       let h=width/ratio
       photos.append(Photo(path:path,x:(540-width)/2,y:height,w:width,h:h))
       height+=h+11
    }
    height+=photos.isEmpty ? 1:5
 }
}
let layouts=doc.cards.map(Layout.init)
let W:CGFloat=540,H:CGFloat=ceil(206+layouts.reduce(CGFloat(0)){$0+$1.height+14}+49)
let scale=min(2,7500/H)
guard scale>=0.65,doc.totals.count==3 else {exit(2)}
let bitmap=NSBitmapImageRep(bitmapDataPlanes:nil,pixelsWide:Int(W*scale),pixelsHigh:Int(H*scale),bitsPerSample:8,samplesPerPixel:4,hasAlpha:true,isPlanar:false,colorSpaceName:.deviceRGB,bytesPerRow:0,bitsPerPixel:0)!
NSGraphicsContext.saveGraphicsState()
NSGraphicsContext.current=NSGraphicsContext(bitmapImageRep:bitmap)!
NSGraphicsContext.current!.cgContext.scaleBy(x:scale,y:scale)
NSGraphicsContext.current!.imageInterpolation = .high
func ink(_ n:Int)->NSColor {NSColor(srgbRed:CGFloat(n>>16)/255,green:CGFloat((n>>8)&255)/255,blue:CGFloat(n&255)/255,alpha:1)}
let navy=0x152e45, mute=0x506575, teal=0x087365, gold=0xffd58a, white=0xffffff
func rect(_ x:CGFloat,_ y:CGFloat,_ w:CGFloat,_ h:CGFloat)->NSRect {NSRect(x:x,y:H-y-h,width:w,height:h)}
func block(_ x:CGFloat,_ y:CGFloat,_ w:CGFloat,_ h:CGFloat,_ c:Int,_ r:CGFloat=0){
 ink(c).setFill();NSBezierPath(roundedRect:rect(x,y,w,h),xRadius:r,yRadius:r).fill()
}
func label(_ t:String,_ x:CGFloat,_ cy:CGFloat,_ f:CGFloat,_ c:Int=0x152e45,_ weight:NSFont.Weight = .regular,_ align:CGFloat=0){
 let attrs:[NSAttributedString.Key:Any]=[.font:NSFont.systemFont(ofSize:f,weight:weight),.foregroundColor:ink(c)]
 let s=(t as NSString).size(withAttributes:attrs)
 let left=x-s.width*align
 (t as NSString).draw(at:NSPoint(x:left,y:H-cy-s.height/2),withAttributes:attrs)
}
func card(_ y:CGFloat,_ h:CGFloat){
 block(17,y+2,506,h,0xdfe6e7,17)
 block(17,y,506,h,white,17)
}
func star(_ x:CGFloat,_ y:CGFloat,_ r:CGFloat) {
 let p=NSBezierPath()
 for i in 0...7 {
 let th=CGFloat(i)*(.pi/4), l=i%2==0 ? r : r*0.29
 let pt=NSPoint(x:x+cos(th)*l,y:H-y+sin(th)*l)
 if i==0{p.move(to:pt)}else{p.line(to:pt)}
 }
 p.close();ink(gold).setFill();p.fill()
}
block(0,0,W,H,0xeff3f4)
NSGradient(starting:ink(0x13263e),ending:ink(0x1f4553))!.draw(in:rect(0,0,W,190),angle:12)
NSGraphicsContext.saveGraphicsState()
NSBezierPath(rect:rect(0,0,W,190)).addClip()
for i:CGFloat in [128,149,178]{
 let p=NSBezierPath(ovalIn:rect(423-i,-47-i,i*2,i*2));p.lineWidth=0.6;ink(0x40616d).setStroke();p.stroke()
}
NSGraphicsContext.restoreGraphicsState()
star(326,38,5);star(363,25,2.5);star(394,72,3.5)
let bad=doc.kind=="error"
label(doc.title,28,38,25,white,.bold)
label(doc.clock,29,75,16,0xc3d7e3,.medium)
block(397,21,114,37,bad ? 0xffdacd:0xc2f3df,18)
label((bad ? "!  ":"✓  ")+String(doc.state.prefix(5)),454,39,16,bad ? 0x943d31:0x105f52,.bold,0.5)
block(30,98,480,1,0x496171)
for x:CGFloat in [184,353]{block(x,118,1,48,0x496171)}
for (i,x) in [CGFloat(103),269,436].enumerated() {
 label(doc.totals[i],x,130,27,i==0 ? gold:white,.bold,0.5)
 label(["已确认原石","消耗树脂","剩余树脂"][i],x,161,15,0xc9e0e6,.medium,0.5)
}
var y:CGFloat=206
for section in layouts {
 card(y,section.height)
 label(section.data.title,35,y+27,20,navy,.bold)
 let isBlessing=section.data.pictures.first?.hasSuffix("-blessing.jpg")==true
 let cost=section.data.cost
 label(cost,isBlessing ? 361:505,y+27,16,cost=="0 树脂" ? mute:teal,.semibold,1)
 for (idx,str) in section.text.enumerated(){
    label(str,35,y+58+CGFloat(idx)*24,16,mute,.medium)
 }
 if section.arrow>0 {label("⟶",270,y+section.arrow-2,32,teal,.medium,0.5)}
 for pic in section.photos {
    guard let im=NSImage(contentsOfFile:pic.path) else {continue}
    let dest=rect(pic.x,y+pic.y,pic.w,pic.h)
    NSGraphicsContext.saveGraphicsState()
    NSBezierPath(roundedRect:dest,xRadius:8,yRadius:8).addClip()
    im.draw(in:dest)
    NSGraphicsContext.restoreGraphicsState()
 }
 y+=section.height+14
}
label((bad ? "":"✓  ")+doc.footer,270,y+16,16,bad ? 0x943d31:teal,.semibold,0.5)
NSGraphicsContext.restoreGraphicsState()
if let bytes=bitmap.representation(using:.jpeg,properties:[.compressionFactor:0.93]){
 FileHandle.standardOutput.write(bytes)
}
