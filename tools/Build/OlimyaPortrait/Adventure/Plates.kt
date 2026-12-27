import javax.imageio.ImageIO

// The supplied 1024 canvas uses screen coordinates. Protect transparent gaps
// between curls and the jaw, and extend hidden paint only under foreground.
internal fun underlap(layer:String,x:Int,y:Int)=
    layer.startsWith("Hair") && x in 386..621 && y in 221..490
internal fun trim(layer:String,x:Int,y:Int,distance:Int)=
    // Taper the hidden strand by its final contour. A distance cutoff would
    // leave shelves at the pixel steps in the elbow underneath it.
    (layer=="HairLeft" && y in 430..491 &&
        x>417-21*smooth(434.0,486.0,y.toDouble())) ||
    (layer=="Bodice" && distance>10 && !(x in 525..573 && y in 313..426)) ||
    (layer=="LegLeft" && y>=643 && (x<427 || x>504)) ||
    (layer=="LegRight" && y>=691 && x>591) ||
    (layer=="Hat" && y>265 && x>589 && distance>1)

internal fun character():List<Plate>{
    val input=ImageIO.read(root.resolve("assets/source/Olimya-Adventure.png").toFile())
    require(input.width==1024 && input.height==1024)
    val a=Canvas(input)
    for(i in a.src.indices)if(a.src[i] ushr 24<4)a.src[i]=0
    val eyes=Eyes.cut(input,a.src)
    with(a){
        // Two forearms cross with the nearer cuff hiding the base of the rear hand.
        mark("HandFront",0,"476 459 481 438 484 435 511 429 534 415 553 408 570 412 571 419 575 421 588 424 590 431 580 431 585 436 585 442 576 442 574 447 566 449 551 446 535 448 512 454 490 457 478 462")
        mark("HandBack",1,"419 401 429 400 442 405 450 413 459 424 463 432 448 432 439 429 424 427 415 420 416 412")
        // Both face-framing locks pass over the shoulders. Bind complete locks,
        // including their tapered ends, instead of loose pieces between sleeves.
        mark("LockLeft",0,"472 264 486 264 489 282 487 300 488 317 487 333 481 342 469 350 457 358 452 367 443 375 436 379 437 368 441 354 452 350 462 345 470 333 471 320 466 303")
        mark("LockRight",0,"576 268 588 270 588 290 573 313 564 328 554 341 552 356 559 368 563 376 559 390 556 400 545 400 541 393 550 384 550 375 542 367 533 362 531 347 543 332 558 314 570 291")
        mark("CuffFront",6,"414 412 429 427 451 430 489 429 481 443 479 457 492 459 492 488 463 524 450 520 414 482 412 476 408 472 404 468 400 464 400 438 404 436 404 432 407 430 409 424 412 420")
        mark("CuffBack",9,"477 441 558 416 598 421 592 463 578 484 537 515 500 539 486 521 475 487")
        mark("UpperRight",9,"550 335 566 323 589 324 596 328 600 333 604 338 604 367 600 368 600 383 597 384 597 391 604 394 607 398 604 406 600 409 600 426 584 433 560 420 546 373")
        mark("UpperLeft",9,"416 392 440 353 446 334 464 321 485 318 466 348 450 361 440 389 441 414 420 416")
        mark("Jewel",1,"497 329 513 326 527 330 520 346 506 355 504 366 492 368 493 354 501 350")
        mark("Charm",0,"384 191 412 180 421 212 410 225 380 226")
        mark("Tip",1,"370 156 435 115 478 92 505 100 501 149 461 175 440 161 410 165 408 188 371 189")
        mark("Hat",5,"344 225 426 216 404 167 424 99 633 94 690 164 674 262 597 267 592 229 574 199 565 188 530 206 504 224 475 241 454 281 367 286")
        mark("Earring",0,"486 278 497 279 502 292 495 308 484 305")
        mark("Head",6,"457 222 515 193 575 165 601 215 599 278 585 278 581 263 565 289 550 301 540 305 521 295 501 282 493 283 480 263 462 295")
        // Supply overlap beneath the entire turning lock and the fingers.
        mark("Bodice",21,"475 286 512 273 544 285 591 334 570 371 565 421 556 456 433 456 410 410 432 361")
        mark("CoatLeft",9,"397 468 455 490 441 549 414 615 394 697 375 800 384 916 247 869 251 604")
        mark("CoatRight",9,"517 495 584 469 647 534 832 718 751 892 634 919 630 801 601 714 552 620 526 576")
        mark("Skirt",9,"413 426 557 420 581 611 568 629 544 629 532 605 531 631 435 630 406 616")
        mark("FootLeft",0,"408 874 478 873 497 859 517 871 518 1012 392 1013")
        mark("FootRight",0,"550 859 641 870 657 1016 541 1016")
        mark("LegLeft",8,"421 608 501 616 491 739 506 780 486 872 460 886 441 758")
        mark("LegRight",8,"497 604 549 606 574 650 581 719 604 777 619 880 571 879 540 726")
        mark("HairLeft",13,"249 180 498 181 491 461 420 505 375 547 242 509")
        mark("HairRight",13,"515 205 692 202 704 530 599 534 538 475")
        mark("Lining",12,"0 0 1024 0 1024 1024 0 1024")
    }
    // Before expanding the hidden curls, keep the warm stepped ink with
    // the sleeve. One stray dark contour can stain the whole underpaint.
    fun reclaim(hairName:String,sleeveName:String,xs:IntRange,ys:IntRange){
        val hair=a.parts.indexOf(hairName)+1
        val sleeve=a.parts.indexOf(sleeveName)+1
        for(y in ys)for(x in xs){
            val i=y*1024+x;val v=a.src[i]
            if(a.occupied[i]==hair && (v ushr 16 and 255)-(v and 255)>10)a.occupied[i]=sleeve
        }
    }
    reclaim("HairLeft","CuffFront",390..430,416..490)
    reclaim("HairRight","UpperRight",557..608,319..423)
    // Hand-painted pixel steps along the legs take precedence over polygon interpolation.
    val lining=a.parts.indexOf("Lining")+1
    for(side in listOf("Left","Right")){
        val leg=a.parts.indexOf("Leg"+side)+1
        val left=side=="Left"
        for(y in 630..854)for(x in if(left)420..506 else 507..612){
            val i=y*1024+x;val v=a.src[i]
            val skin=(v ushr 16 and 255)-(v and 255)
            val inside=left || x<550+(y-629)*.54
            if(skin>12&&inside)a.occupied[i]=leg
            else if(a.occupied[i]==leg&&skin<6)a.occupied[i]=lining
        }
    }
    // Gold stars in the lining can share the shin's colours. Keep only the
    // component connected to the calf; a star straddling the two leg masks
    // must follow the lining as a whole, including its antialiased edge.
    for((side,cx) in listOf("Left" to 470,"Right" to 556)){
        val leg=a.parts.indexOf("Leg"+side)+1
        val seen=BooleanArray(a.src.size)
        val queue=ArrayDeque<Int>()
        val start=710*1024+cx
        check(a.occupied[start]==leg)
        queue.add(start);seen[start]=true
        val offsets=intArrayOf(-1,1,-1024,1024,1025,1023,-1023,-1025)
        while(queue.isNotEmpty()){
            val i=queue.removeFirst()
            for(delta in offsets){
                val k=i+delta
                if(!seen[k] && a.occupied[k]==leg && a.src[k] ushr 24>0){
                    queue.add(k)
                    seen[k]=true
                }
            }
        }
        for(y in 630..825)for(x in 420..612){
            val i=y*1024+x
            if(a.occupied[i]==leg && !seen[i])a.occupied[i]=lining
        }
    }
    // All visible paint between the lining's hem and the left boot belongs to
    // the planted leg. A single dark pixel here otherwise drags a patch of
    // extrapolated lining into the ankle silhouette as the skirt blows right.
    val ankle=a.parts.indexOf("LegLeft")+1
    for(y in 824..874)for(x in 440..510){
        val i=y*1024+x
        if(a.occupied[i]==lining)a.occupied[i]=ankle
    }
    val parts=a.plates().toMutableList()
    parts.addAll(parts.indexOfFirst{it.id=="Head"}+1,eyes)
    return parts
}
