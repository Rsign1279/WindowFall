import forest from '../assets/wallpapers/luisdelrio.jpg'
import clouds from '../assets/wallpapers/sonoma-clouds.jpg'
import nightfall from '../assets/wallpapers/wallpaper13.jpg'
import blue from '../assets/wallpapers/blue.jpg'
import purple from '../assets/wallpapers/purple.jpg'
import red from '../assets/wallpapers/red.jpg'
import bannalpsee from '../assets/wallpapers/bannalpsee.jpg'
import vivoXFold from '../assets/wallpapers/vivo-x-fold.jpg'
import forestPreview from '../assets/wallpapers/previews/luisdelrio.webp'
import forestSoft from '../assets/wallpapers/soft/luisdelrio.webp'
import cloudsPreview from '../assets/wallpapers/previews/sonoma-clouds.webp'
import cloudsSoft from '../assets/wallpapers/soft/sonoma-clouds.webp'
import nightfallPreview from '../assets/wallpapers/previews/wallpaper13.webp'
import nightfallSoft from '../assets/wallpapers/soft/wallpaper13.webp'
import bluePreview from '../assets/wallpapers/previews/blue.webp'
import blueSoft from '../assets/wallpapers/soft/blue.webp'
import purplePreview from '../assets/wallpapers/previews/purple.webp'
import purpleSoft from '../assets/wallpapers/soft/purple.webp'
import redPreview from '../assets/wallpapers/previews/red.webp'
import redSoft from '../assets/wallpapers/soft/red.webp'
import bannalpseePreview from '../assets/wallpapers/previews/bannalpsee.webp'
import bannalpseeSoft from '../assets/wallpapers/soft/bannalpsee.webp'
import vivoXFoldPreview from '../assets/wallpapers/previews/vivo-x-fold.webp'
import vivoXFoldSoft from '../assets/wallpapers/soft/vivo-x-fold.webp'

// preview: the 480px picker thumbnail. soft: a small, already blurred copy that
// stands in for live glass, which made the GPU blur the whole window per frame.
export const WALLPAPERS = [
  {id:'ods', name:'Portal', image:null},
  {id:'blue', name:'Blue', image:blue, preview:bluePreview, soft:blueSoft},
  {id:'purple', name:'Purple', image:purple, preview:purplePreview, soft:purpleSoft},
  {id:'red', name:'Red', image:red, preview:redPreview, soft:redSoft},
  {id:'bannalpsee', name:'Aurora Lake', image:bannalpsee, preview:bannalpseePreview, soft:bannalpseeSoft},
  {id:'vivo-x-fold', name:'Silver Fold', image:vivoXFold, preview:vivoXFoldPreview, soft:vivoXFoldSoft},
  {id:'forest', name:'Forest', image:forest, preview:forestPreview, soft:forestSoft},
  {id:'clouds', name:'Dawn Clouds', image:clouds, preview:cloudsPreview, soft:cloudsSoft},
  {id:'nightfall', name:'Nightfall', image:nightfall, preview:nightfallPreview, soft:nightfallSoft},
]
