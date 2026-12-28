namespace AgentCanvas

open System
open Avalonia
open Templates

/// The examples use ordinary scene objects. Editing, undo and export follow
/// the same path as a blank canvas assembled from the palette.
module Examples =
    let private violet = "#684AF5"

    let private hand cx cy size color value =
        Draw.withText value {Scene.shape "text" with FontSize=size;Stroke=color;Weight=0.;Handwritten=true}
        |> Scene.centered (Point(cx,cy))

    let private heading x n title = group [
        {oval x 1. 32. 32. "#E8E1FF" with Weight=0.}
        label (x+16.) 17. 19. violet n
        hand (x+80.) 17. 24. navy title
    ]

    let private frame x = group [
        plain x 58. 324. 300. "#EDEDF5"
        {rect (x-4.) 54. 324. 300. paper with Weight=2.6}
        line (x-4.) 85. (x+320.) 85.
        for i,color in List.indexed ["#FF968A";"#FFDB80";"#93DEC2"] do
            {oval (x+10.+float i*12.) 67. 6. 6. color with Weight=1.2}
    ]

    let private stroke c w coords = path "pen" c w coords
    let private envelope x y c =
        stroke c 1.6 [x,y;x+16.,y;x+16.,y+12.;x,y+12.;x,y;x+8.,y+6.;x+16.,y]

    let private field y value icon = group [
        {rect 39. y 226. 36. paper with Stroke="#40414E";Weight=1.7}
        icon
        text 15. muted value |> Scene.at (Point(76.,y+5.))
    ]

    let private curve c w (x,y) (u,v) (a,b) =
        path "arrow" c w [
            for i in 0..28 do
                let t = float i/28.
                let s = 1.-t
                s*s*x+2.*s*t*u+t*t*a,s*s*y+2.*s*t*v+t*t*b
        ]

    let private sidebar () = group [
        line 565. 85. 565. 354.
        plain 515. 104. 38. 33. "#E6E0FF"
        stroke violet 2. [525.,120.;534.,112.;543.,120.;540.,117.;540.,128.;528.,128.;528.,117.]
        stroke violet 2. [532.,128.;532.,122.;536.,122.;536.,128.]
        for x in [526.;536.] do
            for y in [158.;168.] do rect x y 6. 6. paper
        for x,h in [526.,8.;533.,16.;540.,11.] do rect x (214.-h) 4. h paper
        envelope 526. 241. navy
    ]

    let private chart () = group [
        {rect 583. 147. 222. 91. "#F9F8FF" with Weight=1.7}
        for y in [171.;196.;220.] do
            stroke "#DEDBEE" 1.25 [598.,y;789.,y]
        let points = [598.,212.;627.,194.;652.,202.;689.,174.;720.,186.;746.,170.;764.,177.;789.,162.]
        stroke violet 3. points
        for x,y in [627.,194.;689.,174.;746.,170.] do
            {oval (x-3.) (y-3.) 6. 6. paper with Stroke=violet}
    ]

    let private ring () = group [
        {rect 583. 251. 102. 83. paper with Weight=1.7}
        {oval 612. 270. 44. 44. paper with Stroke="#E5DEFF";Weight=13.}
        stroke accent 13. [
            for i in 0..32 do
                let a = float i*Math.PI/24.
                634.+22.*sin a,292.-22.*cos a
        ]
    ]

    let private histogram () = group [
        {rect 698. 251. 107. 83. paper with Weight=1.7}
        for i,(h,c) in List.indexed [23.,"#BBA9FF";42.,"#8C70F6";30.,"#C6B8FF";55.,"#8360EF"] do
            {rect (711.+float i*21.) (320.-h) 12. h c with Weight=1.4}
    ]

    let login () = [|
        heading 0. "1" "登录页"
        heading 506. "2" "工作台"
        frame 0.
        frame 506.
        hand 152. 122. 25. navy "欢迎回来"
        field 158. "邮箱地址" (envelope 52. 170. "#676A77")
        field 208. "••••••••" (group [
            {rect 54. 225. 12. 9. paper with Stroke="#676A77";Weight=1.5}
            stroke "#676A77" 1.5 [56.,225.;56.,220.;58.,218.;62.,218.;64.,220.;64.,225.]
        ])
        group [
            {rect 39. 262. 226. 39. accent with Stroke="#302949"}
            hand 152. 281. 20. paper "登 录"
        ]
        label 219. 321. 13. violet "忘记密码？"
        curve violet 3.6 (339.,209.) (404.,173.) (479.,204.)
        hand 411. 151. 22. violet "登录成功"
        group [
            stroke violet 2.7 [464.,141.;468.,122.]
            stroke violet 2.7 [476.,144.;489.,130.]
            stroke violet 2.7 [485.,148.;497.,144.]
        ]
        sidebar()
        hand 623. 117. 20. navy "数据概览"
        group [
            {oval 779. 101. 28. 28. "#FDE6A0" with Weight=1.6}
            stroke navy 2. [788.,114.]
            stroke navy 2. [797.,114.]
            stroke navy 1.7 [789.,119.;793.,121.;797.,119.]
        ]
        chart()
        ring()
        histogram()
        curve "#414253" 2.3 (292.,421.) (196.,420.) (202.,329.)
        Draw.withText " 忘记密码时，\n 跳转到重置页" {Scene.shape "note" with X=305.;Y=375.;W=202.;H=85.;FontSize=19.;Angle= -0.07}
        curve violet 2.5 (620.,367.) (660.,422.) (755.,392.)
        hand 698. 428. 20. violet "展示最新数据"
    |]

    let private puzzleValues = "1..4.234?1..5.24..2..12.4"
    let private question = "第 2 行第 4 列\n应该填几？"
    let puzzle () =
        let cells =
            puzzleValues.ToCharArray() |> Array.mapi (fun i ch ->
                let color = if i=8 then "#FFE39C" elif i>=5 && i<10 then "#EEE9FF" else Puzzle.fills[0]
                {Value=(if ch='.' then "" else string ch); Fill=color; Emphasis=i=8})
        [| hand 302. 17. 24. navy "每行填入 1 到 5，每个数字只出现一次"
           {Puzzle.create 5 5 true question 68. with X=0.;Y=65.;Cells=cells} |]

    let canExplain (o:Item) =
        o.Kind="grid" && o.Rows=5 && o.Columns=5 && o.Text=question &&
        (o.Cells[5..9] |> Array.map _.Value) = [|"2";"3";"4";"?";"1"|]

    let explain (o:Item) =
        o |> Puzzle.change 2 4 { Value="5";Fill="#00786D";Emphasis=true }
          |> Puzzle.describe "第 2 行已有\n2、3、4、1。\n\n只缺 5，\n所以第 4 列填 5。" o.Labels
