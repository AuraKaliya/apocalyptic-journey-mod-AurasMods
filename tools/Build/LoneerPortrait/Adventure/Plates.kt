import javax.imageio.ImageIO
import kotlin.math.*

internal fun underlap(hair:String,x:Int,y:Int)=
    (hair=="HairLeft" && x in 351..458 && y in 267..394) ||
    (hair=="HairRight" && x in 549..619 && y in 336..449)

internal fun trim(layer:String,x:Int,y:Int,distance:Int)=
    ((layer=="LegLeft" && y>=683 && x<456) ||
    (layer=="LegRight" && y>=722 && x>580) ||
    // Keep the arm overlap behind the sleeve, tapering at the free curl.
    (layer=="HairRight" && y in 417..456 && x>601-(y-438)*.56) ||
    (layer=="OfferSleeve" && x<608 && y in 378..448 && distance>1) ||
    (layer=="FreeSleeve" && x<437 && y in 313..394 && distance>1))

// Masks follow the original RGBA silhouette. First claim wins, front to back.
// Depth is a narrow hidden overlap at an occlusion, never a silhouette dilation.
internal fun character():List<Plate>{
    val original=ImageIO.read(root.resolve("assets/source/Loneer-Adventure.png").toFile())
    require(original.width==1024 && original.height==1024)
    val a=Canvas(original)
    for(i in a.src.indices)if(a.src[i] ushr 24<4)a.src[i]=0
    val eyes=Eyes.cut(original,a.src)
    with(a){
        mark("Star",0,"686 226 811 226 811 352 684 352")
        mark("OfferHand",0,"678 397 675 388 688 374 716 352 816 352 810 410 722 415 687 429")
        mark("FreeHand",0,"253 547 296 515 331 494 344 500 353 511 373 507 348 543 325 579 250 587")
        mark("Watch",0,"561 492 576 491 590 497 603 511 604 534 593 543 599 550 610 567 589 576 588 548 568 543 554 532 551 516 554 502")
        mark("LockLeft",0,"465 247 485 256 481 289 465 313 457 346 445 370 433 400 Q 444 413 439 425 436 419 Q 434 434 441 437 Q 428 444 420 426 417 431 414 422 415 415 425 401 427 376 435 351 451 319 456 295")
        mark("LockRight",0,"556 252 572 255 560 298 550 321 544 355 551 399 Q 558 411 574 411 Q 572 419 567 418 Q 577 434 563 447 554 446 Q 560 444 557 434 Q 543 429 545 411 543 398 531 373 530 339 537 304")
        mark("Head",5,"445 187 462 155 491 128 553 128 582 167 594 212 581 230 576 250 560 255 550 266 531 279 522 283 508 280 490 270 483 261 458 251 451 228 437 226")
        // Keep each ribbon's two ink edges together, including the forked tip.
        // The chain crosses behind the right ribbon instead of cutting it in two.
        mark("SashLeft",0,"473 416 481 414 C 465 486 423 486 392 511 Q 372 528 357 566 349 570 Q 353 523 391 501 C 425 481 454 482 473 416")
        mark("SashRight",0,"488 415 493 414 Q 500 430 504 454 C 510 476 526 498 528 525 Q 530 548 521 587 513 578 504 578 C 508 552 522 532 516 510 C 496 492 491 451 488 415")
        mark("Chain",1,"478 421 484 422 493 438 507 450 Q 534 470 561 477 565 453 560 445 564 441 570 453 567 477 574 482 572 499 557 497 554 481 Q 505 463 485 438")
        mark("OfferSleeve",7,"548 337 563 301 578 297 593 308 606 340 615 347 626 374 634 390 643 393 671 385 682 376 690 383 721 402 716 512 681 510 617 462 602 447 593 431 589 417 579 392 570 375 564 383 558 371")
        mark("FreeSleeve",7,"449 304 465 313 463 348 441 397 429 448 410 486 385 515 368 533 319 507 320 476 378 444 399 416 411 389 409 384 415 367 414 357 423 352 427 331 Q 431 307 449 308")
        mark("Bodice",10,"456 311 484 290 482 252 532 250 536 292 564 303 561 359 567 389 549 417 538 439 482 432 438 416 439 390 422 350")
        mark("Skirt",13,"445 399 538 407 531 480 540 526 520 567 505 605 490 631 449 656 412 704 403 682 417 644 426 571")
        mark("IvoryLeft",7,"449 415 477 420 456 559 429 618 414 691 434 751 404 801 371 816 327 791 312 763 369 690 403 605 349 609 387 542")
        mark("IvoryRight",8,"514 412 556 403 573 453 616 587 579 582 601 644 646 701 700 742 673 796 638 781 597 751 572 698 550 683 528 637 510 612")
        mark("FootLeft",0,"423 867 471 867 492 958 455 997 399 997 398 940 421 935")
        mark("FootRight",0,"586 868 640 868 644 939 660 961 656 1011 586 1011")
        mark("LegLeft",10,"434 647 497 611 495 636 485 699 478 732 478 787 462 878 425 878 430 806 429 770 438 721 435 675")
        mark("LegRight",10,"506 598 562 610 579 685 584 709 589 737 609 765 616 829 623 883 591 878 579 824 555 750 540 721 529 676")
        mark("Veil",6,"433 191 466 145 494 125 555 126 604 202 638 286 622 326 585 304 566 224 463 211 435 271 401 285 371 313 350 331 342 286 393 240")
        mark("HairLeft",16,"264 170 510 170 502 440 452 472 382 467 271 451")
        mark("HairRight",16,"514 146 668 216 667 404 625 459 599 500 566 457 518 411")
        mark("CoatLeft",8,"189 420 453 420 453 538 407 613 387 706 405 829 433 940 239 956")
        mark("CoatRight",8,"550 413 830 418 852 928 633 957 657 811 640 782 623 744 588 616")
        mark("Lining",14,"0 0 1024 0 1024 1024 0 1024")
    }
    // Keep the ink of the shins with their owner even where the scalloped hem
    // crosses a knee. Reassign the shaded skirt to the lining before extending it.
    fun part(name:String)=a.parts.indexOf(name)+1
    val lining=part("Lining")
    for(side in listOf("Left","Right")){
        val leg=part("Leg"+side)
        for(y in 685..866)for(x in if(side=="Left")423..494 else 526..629){
            val ix=y*1024+x
            val v=a.src[ix]
            val red=(v ushr 16 and 255)-(v and 255)
            if(red>16 && (side=="Left"||x<586+max(0,y-724)*.68) && (side=="Right"||x>=430))
                a.occupied[ix]=leg
            else if(a.occupied[ix]==leg&&red<3)a.occupied[ix]=lining
        }
    }
    val parts=a.plates().toMutableList()
    parts.addAll(parts.indexOfFirst{it.id=="Head"}+1,eyes)
    return parts
}
