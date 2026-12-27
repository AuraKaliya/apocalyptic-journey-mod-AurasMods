import javax.imageio.ImageIO
import kotlin.math.*

// Screen coordinates on the transparent 1024px adventure master. Keep the
// negative space between hair and moon. Propagate colour under occluders only.
internal fun underlap(layer:String,x:Int,y:Int)=
    (layer=="Moon" && y in 300..750) || (layer.startsWith("Hair") && x in 360..657 && y in 190..475)
internal fun trim(layer:String,x:Int,y:Int,distance:Int)=when(layer){
    "NearLeg","FarLeg"->y<575 || (y>796 && distance>3)
    "Moon"->distance>15 && y<500 && x in 351..663
    "HairLeft","HairRight"->y>480 && distance>1 || (y in 398..469 && x<287) || (y>440 && x<310 && distance>2)
    "Dress"->y<294 && distance>5
    else->false
}

internal fun character():List<Plate>{
    val im=ImageIO.read(root.resolve("assets/source/Columbina-Adventure.png").toFile())
    require(im.width==1024&&im.height==1024)
    val a=Canvas(im)
    for(i in a.src.indices)if(a.src[i] ushr 24<4)a.src[i]=0
    with(a){
        mark("HighHand",0,"461 438 467 422 477 407 488 406 507 408 518 433 502 438 489 453 472 453 476 431")
        mark("LowHand",0,"249 448 265 428 283 421 309 427 315 450 292 452 290 469 264 465 261 445")
        mark("HighArm",3,"506 408 520 410 565 389 573 380 558 343 590 351 607 394 604 401 589 414 532 433 511 433")
        mark("LowArm",3,"308 427 356 407 391 385 405 344 433 324 439 356 421 404 401 416 350 437 311 452")
        mark("Shawl",3,"526 302 558 310 584 314 599 336 608 369 600 377 586 357 558 351 540 334")
        mark("LockLeft",1,"466 220 491 230 490 263 470 287 451 295 448 319 420 342 417 326 397 307 421 286 446 273 445 250")
        mark("LockRight",1,"552 229 570 246 574 269 549 284 532 298 532 321 545 348 518 344 500 332 501 313 527 283 524 262")
        mark("Gem",3,"455 302 469 306 473 318 484 308 491 315 487 334 463 337 452 327")
        mark("NeckBow",3,"470 260 479 246 498 262 526 251 530 284 513 279 511 306 493 298 490 276 469 295 462 281")
        mark("Head",4,"425 200 462 186 460 160 494 115 549 117 580 146 584 208 599 233 574 229 573 259 565 244 551 239 535 256 510 250 490 232 481 247 458 237 461 208")
        mark("WingLeft",6,"383 152 401 122 448 125 416 83 431 41 537 100 480 193 438 191")
        mark("WingRight",6,"540 147 562 104 602 73 620 201 572 184")
        mark("Stream",3,"367 243 369 211 471 189 451 216 413 224")
        mark("Knot",2,"422 383 433 366 467 357 511 368 494 399 470 386 467 407 459 422 454 399 455 382 437 403")
        mark("WaistBow",2,"529 428 558 417 577 446 610 459 654 496 631 497 578 473 554 447 533 451")
        mark("Dress",12,"432 283 479 242 545 249 593 320 559 336 541 366 531 382 544 407 560 450 497 491 400 466 433 389 422 339 393 373 386 358 407 319")
        mark("Skirt",9,"413 374 535 383 553 441 610 461 697 541 750 576 752 606 722 640 664 630 644 630 625 640 562 628 532 612 513 602 491 600 475 590 453 604 414 612 379 631 276 616 255 594 331 534 360 503 405 459")
        mark("NearTie",1,"553 742 573 721 586 744 573 748 600 758 635 756 634 784 577 777")
        mark("FarTie",1,"450 896 447 808 481 808 489 841 471 896")
        // Near thigh overlaps the trailing knee. The two ankles never share a chain.
        mark("NearLeg",2,"467 574 541 594 507 664 506 676 545 701 565 734 594 791 638 813 640 916 572 922 567 813 527 765 486 728 449 691 445 676")
        mark("FarLeg",6,"416 593 458 589 499 680 519 744 520 805 533 869 557 885 574 1017 471 1013 482 819 463 755 439 678")
        mark("TailLeft",8,"246 863 328 741 367 676 437 661 423 746 398 790 310 875 233 897")
        mark("TailRight",8,"582 665 684 627 762 764 780 870 712 907 690 784 621 770")
        mark("Lining",17,"267 581 406 432 524 452 694 567 746 615 702 682 661 730 591 673 557 698 475 707 419 682 390 693 355 724 313 679")
        mark("HairLeft",12,"181 467 200 354 323 271 462 188 511 155 494 428 450 479 405 461 356 542 298 539 272 471")
        mark("HairRight",12,"501 166 587 204 722 345 809 430 790 559 643 549 600 476 508 433")
        mark("Moon",25,"0 0 1024 0 1024 1024 0 1024")
    }
    fun idx(id:String)=(a.parts.indexOf(id)+1).also{check(it>0)}
    val moon=idx("Moon");val l=idx("HairLeft");val r=idx("HairRight")
    val near=idx("NearLeg");val far=idx("FarLeg");val lining=idx("Lining")
    val skirt=idx("Skirt");val tl=idx("TailLeft");val tr=idx("TailRight")
    val head=idx("Head");val wing=idx("WingLeft");val stream=idx("Stream")
    val low=idx("LowArm");val high=idx("HighArm")
    val handL=idx("LowHand");val handH=idx("HighHand")
    val belt=idx("WaistBow");val ribbon=idx("NearTie");val ribbon2=idx("FarTie")
    val dress=idx("Dress")
    // Trace the dress edge independently of the hair crossing it. In the two
    // narrow gaps behind the wrists use colour to keep even one-pixel wisps.
    val skirtShape=path("412 405 534 411 558 444 611 481 640 509 657 521 684 535 717 556 743 577 750 586 745 607 713 642 665 625 628 635 560 625 512 601 463 581 414 614 329 632 268 612 265 596 279 577 303 552 345 525 359 504 376 479 388 463 406 451")
    val edge=path("264 597 265 606 274 622 290 638 304 647 330 653 320 673 318 683 323 692 335 700 365 714 401 687 529 709 594 686 643 676 675 704 700 689 716 674 716 665 701 642 727 627 744 606 750 585 733 574 303 563")
    val leftTail=path("400 686 430 687 420 765 412 798 373 811 274 885 215 890 271 828 337 748 360 706 389 696")
    val rightTail=path("594 675 643 665 700 711 790 766 794 898 723 905 644 778")
    val legLine=path("427 608 460 599 463 583 530 601 503 662 501 673 529 696 554 736 511 746 451 704")
    val wrap=path("505 738 549 732 557 746 577 786 560 830 518 754")
    val nearTie=path("554 744 570 724 582 740 571 747 593 758 628 755 633 778 569 774")
    for(y in 60..987)for(x in 159..861){
        val i=y*1024+x;val id=a.occupied[i];val v=a.src[i]
        if(v ushr 24==0)continue
        val red=v ushr 16 and 255;val green=v ushr 8 and 255;val blue=v and 255
        val hair=(green<141 && blue<177 && red>green-14) || (green<166&&red>green+10&&blue>green)
        val flesh=red>blue+11 && red>green+7 && (green+19>=blue || red>blue+46) && (red>150 || blue<98)
        val cloth=blue>red+7 && green>red-22
        val h=if(x<491)l else r
        fun on(p:java.awt.geom.Path2D.Double)=p.contains(x+.5,y+.5)
        a.occupied[i]=when{
            id==moon && x in 404..559 && y<161->wing
            id==moon && x in 400..620 && y in 161..233->head
            y in 461..468 && x in 265..282 && id!=handL->moon
            (id==l||id==moon) && x in 365..459 && y in 200..244 && green>137->stream
            id==l && x>474 && y<259->head
            id==l && x<410 && y<235 && green>76->stream
            y in 348..403 && x in 555..607 && red>blue+12 && green+11>blue && id!=dress->high
            y in 420..463 && x in 252..302 && red>blue+17 && (green+12>=blue||red>blue+37)->handL
            y in 400..465 && x in 250..282 && id!=handL && !hair->moon
            y>=748 && x in 385..427 && x<430-(y-690)*.125->tl
            y>=734 && x in 606..680 && x>594+(y-675)*.51->tr
            y in 737..802 && on(wrap)->near
            y in 746..802 && x in 477..517 && x<=512+(y-750)*.12->far
            y>=753 && x in 550..635 && id==ribbon->ribbon
            // Sleeves end at the upper arm. Trace both hands along the ink
            // edge, then let each forearm underlap only its own wrist.
            y in 360..465 && x in 245..435 && (id==low||id==handL||id==l||id==moon||id==skirt||id==dress) && (x<391||y<414)->when{
                flesh && (id==handL||id==low||y>569-.488*x && y<565-.339*x && x in 305..410) && (x<301||y<453)->if(x<311)handL else low
                x<286 && y>445 && red>blue+5 && y<465->handL
                hair->l
                x<380->moon
                x<408 && y<404->l
                else->dress
            }
            y in 351..452 && x in 462..610 && (id==high||id==handH||id==r||id==skirt||id==dress||id==belt)->when{
                flesh && (id==high||id==handH||y>680-.5*x && y<684-.47*x)->if(x<515)handH else high
                x>538&&hair->r
                id!=high&&id!=handH->id
                x<541->dress
                y>419->belt
                else->r
            }
            // The top skirt boundary cuts across the last two hair locks.
            y in 411..595 && (id==l||id==r||id==skirt||id==moon||id==lining)&&on(skirtShape)->skirt
            y in 256..577 && (id==l||id==r||id==moon||id==skirt||id==lining)->when{
                x in 372..626 && (x<410||x>535) && (hair||!cloth)->h
                x in 386..579 && cloth->dress
                x in 566..649 && cloth && y in 449..492->belt
                x in 352..647 && !cloth->h
                y<543 && hair && x in 202..792->h
                y>=491 && x in 322..685 && green<140 && blue>red+23->skirt
                else->moon
            }
            // No split through the white lace or through the open knee.
            y in 578..737 && x in 414..559 && (flesh || on(legLine))->{
                val dividing=if(y<678)463.0-.247*(y-604) else 446.0+.9*(y-678)
                if(x>=dividing)near else far
            }
            y in 570..693 && x in 417..557->when{
                y<612->skirt
                else->lining
            }
            y in 694..799 && x in 423..598 && !flesh->when{
                x>=554 && on(nearTie)->ribbon
                y>=748 && id==near && x>=516+.82*(y-751)->near
                y<708 && (x<460||x>=498) && green<138->lining
                else->moon
            }
            y>=764 && x in 445..550 && id==moon->if(x<486 && y>=805)ribbon2 else far
            y>=759 && x in 565..639 && id==moon->if(y<782)ribbon else near
            y>=674 && (id==tl||id==tr||id==lining||id==moon)->when{
                on(leftTail)->tl
                on(rightTail)->tr
                y<712 && on(edge)->lining
                else->moon
            }
            y in 540..683 && (id==lining||id==moon||id==skirt||id==tr||id==tl)->when{
                y<612 && on(skirtShape)->skirt
                y>=589 && on(edge)->if(id==skirt)skirt else lining
                else->moon
            }
            else->id
        }
        // The points below the last lock belong either to the skirt or the arc.
        if((a.occupied[i]==l||a.occupied[i]==r) && (y>=539 || y>450 && x in 310..701 && blue>red+14 && blue>green+13 && green<163 &&
            x>=402-(y-442)*.99 && x<=619+(y-467)*1.45)){
            a.occupied[i]=if(on(skirtShape)||green<152)skirt else moon
        }
        if(y in 589..674 && (a.occupied[i]==moon||a.occupied[i]==skirt||a.occupied[i]==lining) && (x<333||x>696)){
            if((green<115 || blue>green+48) && on(edge))a.occupied[i]=if(y<621)skirt else lining
            if(green>133 && red>91 && !on(edge))a.occupied[i]=moon
        }
    }
    return a.plates().map {
        when(it.id){
            "Moon"->moonBacking(a,moon,it)
            "HairLeft"->locks(a,l,it)
            "HairRight"->locks(a,r,it)
            else->it
        }
    }
}

// Continue the actual lock across the missing strip at a wrist or elbow.
// Sampling along the strand avoids repeating the outline of the raised arm.
private fun locks(a:Canvas,id:Int,p:Plate):Plate{
    val left=p.id=="HairLeft"
    val shift=if(left)-.23 else .29
    for(y in 331..467)for(x in (if(left)245..442 else 525..616)){
        if(x !in p.x until p.x+p.w || y !in p.y until p.y+p.h)continue
        val k=((y-p.y)*p.w+x-p.x)*4
        if(p.rgba[k+3].toInt()==0)continue
        val own=a.occupied[y*1024+x]==id
        if(own)continue
        if(x<285 && y>394){p.rgba[k+3]=0;continue}
        fun scan(dir:Int):Pair<Int,Int>?{
            for(i in 1..49){
                val z=(y+i*dir)*1024+x+(shift*i*dir).roundToInt()
                if(a.occupied[z]!=id)continue
                val v=a.src[z]
                val red=v ushr 16 and 255;val green=v ushr 8 and 255;val blue=v and 255
                if(v ushr 24>225 && green<120 && blue<159 && blue>green+7 && red<161 && red<blue+44)return v to i
            }
            return null
        }
        val before=scan(-1);val after=scan(1)
        if(before==null && after==null || (x<310 && (before==null||after==null))){
            p.rgba[k+3]=0
            continue
        }
        val (v,d)=before?:after!!
        val (w,e)=after?:before!!
        for(j in 0..2){
            val bit=16-8*j
            p.rgba[k+j]=(((v ushr bit and 255)*e+(w ushr bit and 255)*d)/(d+e)).toByte()
        }
    }
    // Soften just the hidden colour field. Leave every exposed strand sharp.
    repeat(8){
        for(y in 331..467)for(x in (if(left)245..442 else 525..616)){
            if(x !in p.x+1 until p.x+p.w-1 || y !in p.y+1 until p.y+p.h-1)continue
            val k=((y-p.y)*p.w+x-p.x)*4
            if(p.rgba[k+3].toInt()==0 || a.occupied[y*1024+x]==id)continue
            for(j in 0..2){
                fun sample(d:Int)=p.rgba[k+j+if(p.rgba[k+d+3].toInt()==0)0 else d].toInt() and 255
                p.rgba[k+j]=((sample(-4)+sample(4)+sample(-p.w*4)+sample(p.w*4)+2)/4).toByte()
            }
        }
    }
    return p
}

// The crescent is one moving background surface. Extend its own colours only
// under cuts in the original silhouette. Use clean interior samples instead
// of propagating the dark antialiasing of crossing hair onto the moon.
private fun moonBacking(a:Canvas,moon:Int,p:Plate):Plate{
    val inside=path("170 273 288 254 C 286 414 377 521 471 546 601 567 C 692 534 758 439 772 337 849 336 853 564 735 701 567 758 414 758 292 684 168 533")
    val data=IntArray(a.src.size)
    val dist=IntArray(data.size){-1}
    val queue=IntArray(data.size);var first=0;var last=0
    val offsets=intArrayOf(1,-1,1024,-1024)
    for(i in a.src.indices){
        val v=a.src[i];if(v ushr 24==0)continue
        val x=i%1024;val y=i/1024
        val clean=a.occupied[i]==moon && y<764-.00134*(x-508)*(x-508)
        if(clean){
            data[i]=v
            if(y<263 || y>716 || x<202 || x>798 || offsets.all{a.occupied[i+it]==moon}){
                dist[i]=0
                if(v ushr 24>188 && (v ushr 8 and 255)>127)queue[last++]=i
                continue
            }
        }
        if(clean || (inside.contains(x+.5,y+.5) && y<762-.00142*(x-508)*(x-508)))dist[i]=-2
    }
    val start=last
    while(first<last){
        val i=queue[first++];if(dist[i]>28)continue
        for(d in offsets){
            val j=i+d
            if(dist[j]!=-2)continue
            dist[j]=dist[i]+1;data[j]=data[i];queue[last++]=j
        }
    }
    repeat(11){
        for(k in start until last){
            val i=queue[k]
            fun sample(j:Int)=if(dist[j]>=0)data[j] else data[i]
            data[i]=mean(sample(i-1),sample(i+1),sample(i-1024),sample(i+1024))
        }
    }
    return raster(p.id,p.x,p.y,p.w,p.h){x,y->data[y*1024+x]}
}
